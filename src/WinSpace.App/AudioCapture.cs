using System;
using System.Runtime.InteropServices;
using System.Threading;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// Captures sound with Windows' own audio API (WASAPI): the default microphone, or what the default
/// speakers play ("loopback"). Windows converts it to 48 kHz stereo float for us; it lands in an <see cref="AudioRing"/>.
/// </summary>
internal sealed class AudioCapture : IDisposable
{
    private const int CLSCTX_ALL = 23;
    private const int AUDCLNT_SHAREMODE_SHARED = 0;
    private const int AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    private const int AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;
    private const int AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = unchecked((int)0x80000000);
    private const int AUDCLNT_BUFFERFLAGS_SILENT = 0x2;
    private const int eRender = 0, eCapture = 1, eConsole = 0;

    private static readonly Guid AudioClientId = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    private static readonly Guid CaptureClientId = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
    private static readonly Guid FloatFormat = new("00000003-0000-0010-8000-00aa00389b71");

    private readonly AudioRing _ring;
    private readonly IAudioClient _client;
    private readonly IAudioCaptureClient _capture;
    private readonly Thread _thread;
    private volatile bool _running = true;

    public bool IsLoopback { get; }

    /// <summary>Starts capturing. Throws if there is no such device or Windows' privacy settings block the microphone.</summary>
    public AudioCapture(bool loopback, AudioRing ring)
    {
        IsLoopback = loopback;
        _ring = ring;
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        Check(enumerator.GetDefaultAudioEndpoint(loopback ? eRender : eCapture, eConsole, out var device));
        var clientId = AudioClientId;
        Check(device.Activate(ref clientId, CLSCTX_ALL, IntPtr.Zero, out var client));
        _client = (IAudioClient)client;

        var format = Marshal.AllocHGlobal(40);
        try
        {
            WriteFormat(format);
            var flags = AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY | (loopback ? AUDCLNT_STREAMFLAGS_LOOPBACK : 0);
            Check(_client.Initialize(AUDCLNT_SHAREMODE_SHARED, flags, 2_000_000 /* 200 ms */, 0, format, IntPtr.Zero));
        }
        finally
        {
            Marshal.FreeHGlobal(format);
        }
        var captureId = CaptureClientId;
        Check(_client.GetService(ref captureId, out var capture));
        _capture = (IAudioCaptureClient)capture;
        Check(_client.Start());
        _thread = new Thread(Pump) { IsBackground = true, Name = loopback ? "WinSpace speaker capture" : "WinSpace mic capture", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>WAVEFORMATEXTENSIBLE: 48 kHz, 2 channels, 32-bit float.</summary>
    private static void WriteFormat(IntPtr p)
    {
        const int rate = RecordingAudio.SampleRate, channels = RecordingAudio.Channels, bits = 32;
        Marshal.WriteInt16(p, 0, unchecked((short)0xFFFE)); // WAVE_FORMAT_EXTENSIBLE
        Marshal.WriteInt16(p, 2, channels);
        Marshal.WriteInt32(p, 4, rate);
        Marshal.WriteInt32(p, 8, rate * channels * bits / 8);
        Marshal.WriteInt16(p, 12, channels * bits / 8);
        Marshal.WriteInt16(p, 14, bits);
        Marshal.WriteInt16(p, 16, 22); // extra bytes
        Marshal.WriteInt16(p, 18, bits); // valid bits
        Marshal.WriteInt32(p, 20, 3); // front left + right
        var guid = FloatFormat.ToByteArray();
        Marshal.Copy(guid, 0, p + 24, 16);
    }

    private unsafe void Pump()
    {
        var silence = 0;
        while (_running)
        {
            try
            {
                Thread.Sleep(10);
                while (_running && _capture.GetNextPacketSize(out var packet) == 0 && packet > 0)
                {
                    if (_capture.GetBuffer(out var data, out var frames, out var flags, out _, out _) != 0) break;
                    var samples = (int)frames * RecordingAudio.Channels;
                    if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || data == IntPtr.Zero) _ring.WriteSilence(samples);
                    else _ring.Write(new ReadOnlySpan<float>((void*)data, samples));
                    _capture.ReleaseBuffer(frames);
                    silence = 0;
                }
            }
            catch (Exception ex)
            {
                if (++silence == 1) Log.Error(ex); // log once, keep trying
            }
        }
    }

    public void Dispose()
    {
        _running = false;
        _thread.Join(500);
        try { _client.Stop(); } catch (Exception) { }
        Marshal.ReleaseComObject(_capture);
        Marshal.ReleaseComObject(_client);
    }

    private static void Check(int hr)
    {
        if (hr == unchecked((int)0x80070005))
            throw new UnauthorizedAccessException("Windows blocked the microphone. Turn on \"Let desktop apps access your microphone\" in Settings > Privacy & security > Microphone.");
        if (hr == unchecked((int)0x80070490))
            throw new InvalidOperationException("No sound device found.");
        Marshal.ThrowExceptionForHR(hr);
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator
    {
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out int flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
