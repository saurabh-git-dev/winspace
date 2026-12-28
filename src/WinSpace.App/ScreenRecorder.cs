using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Security.Cryptography;
using Windows.Storage;
using Windows.Storage.Streams;
using WinRT;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// Records part or all of one display to an MP4, entirely with Windows' own pieces:
/// Windows.Graphics.Capture hands over each screen frame on the graphics card, Direct3D crops it there,
/// and Windows' encoders (H.264 video, AAC sound; hardware when available) write the file.
/// Sound comes from the microphone and/or what the speakers play, each switched on and off while recording.
/// </summary>
internal sealed class ScreenRecorder
{
    /// <summary>With a still screen, the last picture is sent again this often so sound and picture stay in step.</summary>
    private static readonly TimeSpan Heartbeat = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// One thing being captured (a display or a window) and where its picture goes on the video:
    /// <see cref="Crop"/> of each frame is copied to (<see cref="X"/>, <see cref="Y"/>) on the canvas.
    /// </summary>
    private sealed class Source
    {
        public required GraphicsCaptureItem Item { get; init; }
        public required PixelRect Crop { get; init; }
        public int X { get; init; }
        public int Y { get; init; }
        /// <summary>A window: the frame follows its size, so the pool is remade when it changes.</summary>
        public bool FollowSize { get; init; }
        /// <summary>
        /// For an area (which can move): this display's place on screen. Its part of the area is worked out on
        /// each frame, and its latest picture is kept so a moved area can be redrawn at once.
        /// </summary>
        public PixelRect? Display { get; init; }
        public ID3D11Texture2D? Latest { get; set; }
        public Direct3D11CaptureFramePool? Pool { get; set; }
        public GraphicsCaptureSession? Session { get; set; }
        public Windows.Graphics.SizeInt32 PoolSize { get; set; }
    }

    private PixelRect _region; // an area's place on screen; moves with MoveTo

    private readonly PixelRect _area; // the canvas: (0, 0, width, height) of what's captured
    private readonly int _fps;
    private readonly string _path;
    private readonly object _lock = new();
    private readonly Stopwatch _clock = new();
    private readonly AudioRing _micRing = new();
    private readonly AudioRing _speakerRing = new();
    private readonly List<(Func<GraphicsCaptureItem> Item, PixelRect Crop, int X, int Y, bool FollowSize, PixelRect? Display)> _plan = new();
    private readonly List<Source> _sources = new();

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDirect3DDevice? _winrtDevice;
    private ID3D11Texture2D? _canvas;          // every source's latest picture, in place
    private ID3D11RenderTargetView? _canvasView;
    private bool _dirty;                        // the canvas changed since the last frame sent
    private Task? _encoding;
    private Thread? _pump;
    private RecordingClock _rec = new(TimeSpan.Zero);

    // Video: a request from the encoder waiting for a frame, or a frame waiting for a request.
    private MediaStreamSourceSampleRequest? _videoRequest;
    private MediaStreamSourceSampleRequestDeferral? _videoDeferral;
    private IDirect3DSurface? _pending;
    private TimeSpan _pendingTime;
    private ID3D11Texture2D? _lastTexture; // sent again when the screen is still
    private TimeSpan? _lastKept;
    private TimeSpan? _lastSent;

    // Sound.
    private MediaStreamSourceSampleRequest? _audioRequest;
    private MediaStreamSourceSampleRequestDeferral? _audioDeferral;
    private long _audioFrames;
    private AudioCapture? _mic;
    private AudioCapture? _speakers;

    private volatile bool _stopping;
    private int _frames;

    public string Path => _path;
    public PixelRect Area => _area;

    /// <summary>Where an area or display recording is on screen now (after any moves); empty for a window.</summary>
    public PixelRect Region => _region;
    public TimeSpan Elapsed => _clock.Elapsed;
    public int Frames => _frames;
    public bool IsPaused { get { lock (_lock) return _rec.IsPaused; } }
    public bool MicOn => _mic is not null;
    public bool SpeakersOn => _speakers is not null;

    /// <summary>Raised (on a worker thread) when recording fails after it started, e.g. the display was unplugged.</summary>
    public event Action<Exception>? Failed;

    private ScreenRecorder(PixelRect area, int fps, string path)
    {
        _area = area;
        _fps = RecordingMath.ClampFps(fps);
        _path = path;
    }

    /// <summary>Records an area of one display.</summary>
    /// <param name="monitor">The display (HMONITOR).</param>
    /// <param name="area">What to record, in physical pixels relative to the display's top-left, with even sizes.</param>
    public static ScreenRecorder Start(IntPtr monitor, PixelRect area, int fps, bool showCursor, string path)
    {
        var recorder = new ScreenRecorder(new PixelRect(0, 0, area.Width, area.Height), fps, path);
        recorder._plan.Add((() => Interop.ItemForMonitor(monitor), area, 0, 0, false, null));
        return Launch(recorder, showCursor);
    }

    /// <summary>
    /// Records one app window, wherever it moves. The video has the window's size at the start; if it grows, the
    /// extra is cut off, if it shrinks, the rest is black.
    /// </summary>
    public static ScreenRecorder StartWindow(IntPtr window, int fps, bool showCursor, string path)
    {
        Supported();
        var item = Interop.ItemForWindow(window);
        var (w, h) = RecordingMath.EvenSize(item.Size.Width, item.Size.Height);
        var recorder = new ScreenRecorder(new PixelRect(0, 0, w, h), fps, path);
        recorder._plan.Add((() => item, new PixelRect(0, 0, w, h), 0, 0, true, null));
        return Launch(recorder, showCursor);
    }

    /// <summary>Records all the given displays as one picture, placed as they are arranged.</summary>
    public static ScreenRecorder StartScreens(IReadOnlyList<(IntPtr Monitor, PixelRect Bounds)> displays, int fps, bool showCursor, string path) =>
        StartRegion(displays, RecordingMath.Union(displays.Select(d => d.Bounds)), fps, showCursor, path);

    /// <summary>
    /// Records an area in screen coordinates that may cross displays: each display gives its part. Every display
    /// is captured, so the area can be moved anywhere (<see cref="MoveTo"/>) while recording.
    /// </summary>
    public static ScreenRecorder StartRegion(IReadOnlyList<(IntPtr Monitor, PixelRect Bounds)> displays, PixelRect region, int fps, bool showCursor, string path)
    {
        if (RecordingMath.SplitArea(region, displays.Select(d => d.Bounds).ToList()).Count == 0)
            throw new InvalidOperationException("That area isn't on any display.");
        var (w, h) = RecordingMath.EvenSize(region.Width, region.Height);
        var recorder = new ScreenRecorder(new PixelRect(0, 0, w, h), fps, path) { _region = region };
        foreach (var (monitor, bounds) in displays)
            recorder._plan.Add((() => Interop.ItemForMonitor(monitor), default, 0, 0, false, bounds));
        return Launch(recorder, showCursor);
    }

    /// <summary>Moves the recorded area (same size) to another place on screen, from the next frame on.</summary>
    public void MoveTo(PixelRect region)
    {
        lock (_lock)
        {
            if (_stopping || _context is null || _canvasView is null) return;
            _region = region with { Width = _region.Width, Height = _region.Height };
            // Redraw at once from each display's latest picture: a still display sends no new frames.
            _context.ClearRenderTargetView(_canvasView, new Vortice.Mathematics.Color4(0, 0, 0, 1));
            foreach (var source in _sources) ComposeLocked(source);
            _dirty = true;
        }
    }

    /// <summary>Copies a display's part of the area from its latest picture onto the canvas.</summary>
    private void ComposeLocked(Source src)
    {
        if (src.Display is not { } display || src.Latest is not { } latest) return;
        var desc = latest.Description;
        foreach (var (_, crop, x, y) in RecordingMath.SplitArea(_region, new[] { display }))
        {
            if (RecordingMath.Clip(crop, (int)desc.Width, (int)desc.Height, _area.Width - x, _area.Height - y) is not { } c) continue;
            _context!.CopySubresourceRegion(_canvas!, 0, (uint)x, (uint)y, 0, latest, 0, new Vortice.Mathematics.Box(c.X, c.Y, 0, c.Right, c.Bottom, 1));
        }
    }

    private static void Supported()
    {
        if (!GraphicsCaptureSession.IsSupported())
            throw new NotSupportedException("Screen recording needs Windows 10 version 1903 or later.");
    }

    private static ScreenRecorder Launch(ScreenRecorder recorder, bool showCursor)
    {
        Supported();
        try
        {
            recorder.Begin(showCursor);
            return recorder;
        }
        catch
        {
            recorder.Cleanup();
            throw;
        }
    }

    /// <summary>The same clock as screen frames' SystemRelativeTime (QPC).</summary>
    private static TimeSpan QpcNow() => TimeSpan.FromSeconds(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);

    private void Begin(bool showCursor)
    {
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
            new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 }, out _device).CheckError();
        _context = _device!.ImmediateContext;
        // The encoder uses the same device from its own threads.
        using (var mt = _device.QueryInterface<ID3D11Multithread>()) mt.SetMultithreadProtected(true);
        using (var dxgi = _device.QueryInterface<IDXGIDevice>()) _winrtDevice = Interop.DeviceFrom(dxgi.NativePointer);

        _canvas = NewTexture();
        _canvasView = _device.CreateRenderTargetView(_canvas);
        _context.ClearRenderTargetView(_canvasView, new Vortice.Mathematics.Color4(0, 0, 0, 1));

        foreach (var plan in _plan)
        {
            var item = plan.Item();
            var source = new Source { Item = item, Crop = plan.Crop, X = plan.X, Y = plan.Y, FollowSize = plan.FollowSize, Display = plan.Display, PoolSize = item.Size };
            item.Closed += (_, _) => Fail(new InvalidOperationException(plan.FollowSize ? "The window was closed." : "The display went away."));
            source.Pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
            source.Pool.FrameArrived += (pool, _) => OnFrameArrived(source, pool);
            source.Session = source.Pool.CreateCaptureSession(item);
            source.Session.IsCursorCaptureEnabled = showCursor;
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348))
            {
                // No yellow "being recorded" border (Windows 11); older builds simply keep it.
                try { source.Session.IsBorderRequired = false; } catch (Exception) { }
            }
            _sources.Add(source);
        }

        _rec = new RecordingClock(QpcNow());
        _encoding = Task.Run(EncodeAsync);
        _pump = new Thread(Pump) { IsBackground = true, Name = "WinSpace recording pump" };
        _pump.Start();
        foreach (var source in _sources) source.Session!.StartCapture();
        _clock.Start();
    }

    private ID3D11Texture2D NewTexture() => _device!.CreateTexture2D(new Texture2DDescription
    {
        Width = (uint)_area.Width,
        Height = (uint)_area.Height,
        MipLevels = 1,
        ArraySize = 1,
        Format = Format.B8G8R8A8_UNorm,
        SampleDescription = new SampleDescription(1, 0),
        Usage = ResourceUsage.Default,
        BindFlags = BindFlags.ShaderResource | BindFlags.RenderTarget,
    });

    // ---------------------------------------------------------------- controls

    public void Pause()
    {
        lock (_lock)
        {
            _rec.Pause(QpcNow());
            _clock.Stop();
        }
    }

    public void Resume()
    {
        lock (_lock)
        {
            _rec.Resume(QpcNow());
            // Sound captured while paused is not wanted.
            _micRing.Clear();
            _speakerRing.Clear();
            _clock.Start();
        }
    }

    /// <summary>Switches the microphone. Throws if Windows won't give it (privacy settings, no microphone).</summary>
    public void SetMic(bool on) => Switch(ref _mic, on, loopback: false, _micRing);

    /// <summary>Switches recording what the speakers play.</summary>
    public void SetSpeakers(bool on) => Switch(ref _speakers, on, loopback: true, _speakerRing);

    private void Switch(ref AudioCapture? capture, bool on, bool loopback, AudioRing ring)
    {
        if (on == (capture is not null) || _stopping) return;
        if (on)
        {
            ring.Clear();
            capture = new AudioCapture(loopback, ring);
        }
        else
        {
            capture!.Dispose();
            capture = null;
            ring.Clear();
        }
    }

    // ---------------------------------------------------------------- video

    private void OnFrameArrived(Source src, Direct3D11CaptureFramePool pool)
    {
        try
        {
            using var frame = pool.TryGetNextFrame();
            if (frame is null || _stopping) return;
            var size = frame.ContentSize;

            lock (_lock)
            {
                if (_stopping || _device is null || _context is null || _canvas is null) return;

                // A window changed size: capture at its new size from now on, and blank what it no longer covers.
                if (src.FollowSize && (size.Width != src.PoolSize.Width || size.Height != src.PoolSize.Height))
                {
                    src.PoolSize = size;
                    pool.Recreate(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
                    _context.ClearRenderTargetView(_canvasView, new Vortice.Mathematics.Color4(0, 0, 0, 1));
                }
                if (src.Display is not null)
                {
                    // An area: keep this display's whole picture, then copy its part of the area (if any) from it.
                    using (var texture = Interop.TextureFrom(frame.Surface))
                    {
                        var d = src.Latest?.Description;
                        if (src.Latest is null || d!.Value.Width != (uint)size.Width || d.Value.Height != (uint)size.Height)
                        {
                            src.Latest?.Dispose();
                            src.Latest = _device.CreateTexture2D(new Texture2DDescription
                            {
                                Width = (uint)size.Width,
                                Height = (uint)size.Height,
                                MipLevels = 1,
                                ArraySize = 1,
                                Format = Format.B8G8R8A8_UNorm,
                                SampleDescription = new SampleDescription(1, 0),
                                Usage = ResourceUsage.Default,
                                BindFlags = BindFlags.ShaderResource,
                            });
                        }
                        _context.CopySubresourceRegion(src.Latest, 0, 0, 0, 0, texture, 0, new Vortice.Mathematics.Box(0, 0, 0, size.Width, size.Height, 1));
                    }
                    if (_rec.IsPaused) return;
                    if (RecordingMath.SplitArea(_region, new[] { src.Display.Value }).Count == 0) return; // not in the area
                    ComposeLocked(src);
                }
                else
                {
                    if (_rec.IsPaused) return;
                    var crop = src.FollowSize ? new PixelRect(0, 0, size.Width, size.Height) : src.Crop;
                    if (RecordingMath.Clip(crop, size.Width, size.Height, _area.Width - src.X, _area.Height - src.Y) is not { } c) return;
                    using var texture = Interop.TextureFrom(frame.Surface);
                    _context.CopySubresourceRegion(_canvas, 0, (uint)src.X, (uint)src.Y, 0, texture, 0,
                        new Vortice.Mathematics.Box(c.X, c.Y, 0, c.Right, c.Bottom, 1));
                }
                _dirty = true;

                var time = _rec.Now(frame.SystemRelativeTime);
                if (RecordingMath.KeepFrame(time, _lastKept, _fps)) SendCanvasLocked(time);
            }
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    /// <summary>Sends a copy of the canvas as the next video frame (the encoder keeps it a while).</summary>
    private void SendCanvasLocked(TimeSpan time)
    {
        var target = NewTexture();
        _context!.CopyResource(target, _canvas!);
        _lastTexture?.Dispose();
        _lastTexture = target;
        _lastKept = time;
        _dirty = false;
        DeliverLocked(Interop.SurfaceFrom(target), time);
    }

    /// <summary>Hands a frame to the waiting encoder request, or keeps it (newest only) for the next one.</summary>
    private void DeliverLocked(IDirect3DSurface surface, TimeSpan time)
    {
        if (_videoRequest is not null)
        {
            SendVideoLocked(_videoRequest, surface, time);
            _videoRequest = null;
            var deferral = _videoDeferral;
            _videoDeferral = null;
            deferral?.Complete();
            return;
        }
        _pending?.Dispose(); // the encoder didn't take the previous one yet: keep only the newest
        _pending = surface;
        _pendingTime = time;
    }

    private void SendVideoLocked(MediaStreamSourceSampleRequest request, IDirect3DSurface surface, TimeSpan time)
    {
        // The first picture starts the video; times always move forward.
        time = _lastSent is null ? TimeSpan.Zero : time <= _lastSent.Value ? _lastSent.Value + TimeSpan.FromMilliseconds(1) : time;
        _lastSent = time;
        var sample = MediaStreamSample.CreateFromDirect3D11Surface(surface, time);
        sample.Processed += (_, _) => surface.Dispose();
        request.Sample = sample;
        Interlocked.Increment(ref _frames);
    }

    private void OnSampleRequested(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs args)
    {
        var request = args.Request;
        lock (_lock)
        {
            if (request.StreamDescriptor is AudioStreamDescriptor)
            {
                if (_stopping)
                {
                    request.Sample = null; // end of the sound
                    return;
                }
                _audioRequest = request;
                _audioDeferral = request.GetDeferral();
                return;
            }
            if (_pending is not null)
            {
                SendVideoLocked(request, _pending, _pendingTime);
                _pending = null;
                return;
            }
            if (_stopping)
            {
                request.Sample = null; // end of the video
                return;
            }
            _videoRequest = request;
            _videoDeferral = request.GetDeferral();
        }
    }

    // ---------------------------------------------------------------- the pump: steady frames, sound, and the end

    private void Pump()
    {
        var mix = new float[RecordingAudio.ChunkFrames * RecordingAudio.Channels];
        var pcm = new byte[mix.Length * 2];
        while (true)
        {
            Thread.Sleep(5);
            try
            {
                lock (_lock)
                {
                    if (_stopping)
                    {
                        EndLocked();
                        return;
                    }
                    if (_rec.IsPaused) continue;
                    var now = _rec.Now(QpcNow());

                    // A change held back by the frame rate (or from another display) goes out when its turn comes.
                    if (_dirty && _canvas is not null && RecordingMath.KeepFrame(now, _lastKept, _fps))
                        SendCanvasLocked(now);
                    // A still screen sends no frames: send the last picture again now and then.
                    else if (_lastTexture is not null && _pending is null && _lastSent is { } sent && now - sent >= Heartbeat)
                        DeliverLocked(Interop.SurfaceFrom(_lastTexture), now);

                    if (_audioRequest is not null && RecordingAudio.ChunkDue(_audioFrames, now))
                    {
                        Array.Clear(mix);
                        _micRing.MixInto(mix);
                        _speakerRing.MixInto(mix);
                        RecordingAudio.ToPcm16(mix, pcm);
                        var sample = MediaStreamSample.CreateFromBuffer(CryptographicBuffer.CreateFromByteArray(pcm), RecordingAudio.TimeOf(_audioFrames));
                        sample.Duration = RecordingAudio.TimeOf(RecordingAudio.ChunkFrames);
                        _audioFrames += RecordingAudio.ChunkFrames;
                        _audioRequest.Sample = sample;
                        _audioRequest = null;
                        var deferral = _audioDeferral;
                        _audioDeferral = null;
                        deferral?.Complete();
                    }
                }
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }
    }

    /// <summary>Answers waiting encoder requests with "no more" once stopping (after the last picture went out).</summary>
    private void EndLocked()
    {
        if (_audioRequest is not null)
        {
            _audioRequest.Sample = null;
            _audioRequest = null;
            _audioDeferral?.Complete();
            _audioDeferral = null;
        }
        if (_videoRequest is not null)
        {
            if (_pending is not null)
            {
                SendVideoLocked(_videoRequest, _pending, _pendingTime);
                _pending = null;
            }
            else _videoRequest.Sample = null;
            _videoRequest = null;
            _videoDeferral?.Complete();
            _videoDeferral = null;
        }
    }

    private async Task EncodeAsync()
    {
        var video = new VideoStreamDescriptor(VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)_area.Width, (uint)_area.Height));
        var audio = new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(RecordingAudio.SampleRate, RecordingAudio.Channels, 16));
        var source = new MediaStreamSource(video, audio) { BufferTime = TimeSpan.Zero };
        source.Starting += (_, args) => args.Request.SetActualStartPosition(TimeSpan.Zero);
        source.SampleRequested += OnSampleRequested;

        // Too big for the encoder (all displays side by side): Windows scales it down on the way in.
        var (outWidth, outHeight) = RecordingMath.EncodeSize(_area.Width, _area.Height);
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Audio = AudioEncodingProperties.CreateAac(RecordingAudio.SampleRate, RecordingAudio.Channels, 160_000);
        profile.Video.Width = (uint)outWidth;
        profile.Video.Height = (uint)outHeight;
        profile.Video.Bitrate = RecordingMath.Bitrate(outWidth, outHeight, _fps);
        profile.Video.FrameRate.Numerator = (uint)_fps;
        profile.Video.FrameRate.Denominator = 1;
        profile.Video.PixelAspectRatio.Numerator = 1;
        profile.Video.PixelAspectRatio.Denominator = 1;

        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
        using var stream = await FileRandomAccessStream.OpenAsync(_path, FileAccessMode.ReadWrite, StorageOpenOptions.None,
            FileOpenDisposition.CreateAlways);
        var prepared = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, stream, profile);
        if (!prepared.CanTranscode)
            throw new InvalidOperationException($"Windows' video encoder refused this size ({outWidth}×{outHeight}): {prepared.FailureReason}.");
        await prepared.TranscodeAsync();
    }

    // ---------------------------------------------------------------- stopping

    /// <summary>Stops recording and waits for the MP4 to be finished. Returns its path.</summary>
    public async Task<string> StopAsync()
    {
        _clock.Stop();
        StopCapture();
        lock (_lock)
        {
            // Capture only sends frames when the screen changes: end on the last picture at the stop time.
            if (_lastTexture is not null && _lastSent is not null && _pending is null)
                DeliverLocked(Interop.SurfaceFrom(_lastTexture), _rec.Now(QpcNow()));
            _stopping = true;
        }
        _mic?.Dispose();
        _speakers?.Dispose();
        _mic = _speakers = null;
        try
        {
            if (_encoding is not null) await _encoding.ConfigureAwait(false);
        }
        finally
        {
            Cleanup();
        }
        return _path;
    }

    private void StopCapture()
    {
        foreach (var source in _sources)
        {
            try
            {
                source.Session?.Dispose();
                source.Session = null;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    private void Fail(Exception ex)
    {
        if (_stopping) return;
        Log.Error(ex);
        Failed?.Invoke(ex);
    }

    private void Cleanup()
    {
        _stopping = true;
        _pump?.Join(1000);
        try { _mic?.Dispose(); } catch (Exception) { }
        try { _speakers?.Dispose(); } catch (Exception) { }
        _mic = _speakers = null;
        lock (_lock)
        {
            _pending?.Dispose();
            _pending = null;
            _lastTexture?.Dispose();
            _lastTexture = null;
            foreach (var source in _sources)
            {
                try { source.Session?.Dispose(); } catch (Exception) { }
                try { source.Pool?.Dispose(); } catch (Exception) { }
                source.Latest?.Dispose();
                source.Latest = null;
                source.Session = null;
                source.Pool = null;
            }
            _canvasView?.Dispose();
            _canvasView = null;
            _canvas?.Dispose();
            _canvas = null;
            _winrtDevice?.Dispose();
            _winrtDevice = null;
            _context?.Dispose();
            _context = null;
            _device?.Dispose();
            _device = null;
        }
    }

    /// <summary>The COM bridges between Direct3D 11 and Windows' capture and media APIs.</summary>
    private static unsafe class Interop
    {
        private static readonly Guid GraphicsCaptureItemInteropId = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
        private static readonly Guid GraphicsCaptureItemId = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        private static readonly Guid DxgiInterfaceAccessId = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
        private static readonly Guid Texture2DId = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");

        [DllImport("d3d11.dll", ExactSpelling = true)]
        private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

        [DllImport("d3d11.dll", ExactSpelling = true)]
        private static extern int CreateDirect3D11SurfaceFromDXGISurface(IntPtr dxgiSurface, out IntPtr graphicsSurface);

        [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

        [DllImport("combase.dll", ExactSpelling = true)]
        private static extern int WindowsDeleteString(IntPtr hstring);

        [DllImport("combase.dll", ExactSpelling = true)]
        private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);

        public static IDirect3DDevice DeviceFrom(IntPtr dxgiDevice)
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out var ptr));
            try { return MarshalInterface<IDirect3DDevice>.FromAbi(ptr); }
            finally { Marshal.Release(ptr); }
        }

        public static IDirect3DSurface SurfaceFrom(ID3D11Texture2D texture)
        {
            using var dxgi = texture.QueryInterface<IDXGISurface>();
            Marshal.ThrowExceptionForHR(CreateDirect3D11SurfaceFromDXGISurface(dxgi.NativePointer, out var ptr));
            try { return MarshalInterface<IDirect3DSurface>.FromAbi(ptr); }
            finally { Marshal.Release(ptr); }
        }

        public static ID3D11Texture2D TextureFrom(IDirect3DSurface surface)
        {
            var unknown = ((IWinRTObject)surface).NativeObject.ThisPtr;
            var accessId = DxgiInterfaceAccessId;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in accessId, out var access));
            try
            {
                var textureId = Texture2DId;
                IntPtr texture;
                // IDirect3DDxgiInterfaceAccess::GetInterface is the first method after IUnknown's three.
                var getInterface = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)(*(*(IntPtr**)access + 3));
                Marshal.ThrowExceptionForHR(getInterface(access, &textureId, &texture));
                return new ID3D11Texture2D(texture);
            }
            finally
            {
                Marshal.Release(access);
            }
        }

        public static GraphicsCaptureItem ItemForMonitor(IntPtr monitor) => CreateItem(monitor, slot: 4);

        public static GraphicsCaptureItem ItemForWindow(IntPtr window) => CreateItem(window, slot: 3);

        /// <summary>IGraphicsCaptureItemInterop: CreateForWindow (slot 3), CreateForMonitor (slot 4).</summary>
        private static GraphicsCaptureItem CreateItem(IntPtr handle, int slot)
        {
            const string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
            Marshal.ThrowExceptionForHR(WindowsCreateString(className, className.Length, out var hstring));
            IntPtr factory;
            try
            {
                var interopId = GraphicsCaptureItemInteropId;
                Marshal.ThrowExceptionForHR(RoGetActivationFactory(hstring, ref interopId, out factory));
            }
            finally
            {
                WindowsDeleteString(hstring);
            }
            try
            {
                var itemId = GraphicsCaptureItemId;
                IntPtr item;
                var create = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)(*(*(IntPtr**)factory + slot));
                Marshal.ThrowExceptionForHR(create(factory, handle, &itemId, &item));
                try { return GraphicsCaptureItem.FromAbi(item); }
                finally { Marshal.Release(item); }
            }
            finally
            {
                Marshal.Release(factory);
            }
        }
    }
}
