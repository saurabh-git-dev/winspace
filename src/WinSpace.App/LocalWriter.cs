using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LLama;
using LLama.Common;
using LLama.Native;
using LLama.Sampling;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// "Improve writing" (trial): runs the small writing model on the CPU. Nothing is loaded until the first
/// Improve click; the model leaves memory again after a minute without use. Text never leaves this PC:
/// the only network use is the one-time model download, checked against a pinned checksum.
/// </summary>
internal static class LocalWriter
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly object DownloadGate = new();
    private static LLamaWeights? _weights;
    private static ModelParams? _params;
    private static Timer? _unloadTimer;
    private static bool _nativeConfigured;
    private static Task? _download;
    private static CancellationTokenSource? _downloadCancel;

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinSpace", "models");
    public static string ModelPath => Path.Combine(Folder, Writer.ModelFile);

    /// <summary>The model is on disk (its size checked here; its checksum when it was downloaded).</summary>
    public static bool IsDownloaded => File.Exists(ModelPath) && new FileInfo(ModelPath).Length == Writer.ModelBytes;

    public static bool IsDownloading => _download is { IsCompleted: false };

    /// <summary>0..1 while downloading.</summary>
    public static double DownloadProgress { get; private set; }

    /// <summary>Starts the download, or joins the one under way. It carries on if the card that asked for it closes.</summary>
    public static Task DownloadAsync()
    {
        lock (DownloadGate)
        {
            if (_download is { IsCompleted: false }) return _download;
            _downloadCancel = new CancellationTokenSource();
            DownloadProgress = 0;
            _download = Task.Run(() => Download(_downloadCancel.Token));
            return _download;
        }
    }

    public static void CancelDownload()
    {
        lock (DownloadGate) _downloadCancel?.Cancel();
    }

    private static async Task Download(CancellationToken ct)
    {
        Directory.CreateDirectory(Folder);
        var part = ModelPath + ".part";
        var sw = Stopwatch.StartNew();
        try
        {
            using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("WinSpace");
            using var response = await http.GetAsync(Writer.ModelUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            string hash;
            await using (var source = await response.Content.ReadAsStreamAsync(ct))
            await using (var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true))
            using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[1 << 20];
                long done = 0;
                int n;
                while ((n = await source.ReadAsync(buffer, ct)) > 0)
                {
                    sha.AppendData(buffer, 0, n);
                    await target.WriteAsync(buffer.AsMemory(0, n), ct);
                    done += n;
                    DownloadProgress = Math.Min(1, (double)done / Writer.ModelBytes);
                }
                hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            }

            if (hash != Writer.ModelSha256)
                throw new InvalidDataException("The downloaded model didn't match the expected file, so it wasn't used.");
            File.Move(part, ModelPath, overwrite: true);
            Log.Info($"improve: model downloaded in {sw.Elapsed.TotalSeconds:0} s");
        }
        catch
        {
            try { File.Delete(part); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Rewrites the text; null when nothing usable came back.</summary>
    public static async Task<string?> ImproveAsync(string text, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            _unloadTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            var sw = Stopwatch.StartNew();
            var loaded = _weights is not null;
            if (!loaded) await Task.Run(Load, ct);
            var loadMs = sw.ElapsedMilliseconds;

            var output = await Task.Run(async () =>
            {
                var executor = new StatelessExecutor(_weights!, _params!) { ApplyTemplate = false };
                var inference = new InferenceParams
                {
                    MaxTokens = Writer.MaxTokens(text),
                    AntiPrompts = new[] { Writer.Stop },
                    SamplingPipeline = new DefaultSamplingPipeline { Temperature = 0.2f },
                };
                var sb = new StringBuilder();
                await foreach (var piece in executor.InferAsync(Writer.Prompt(text), inference, ct)) sb.Append(piece);
                return sb.ToString();
            }, ct);

            // Lengths and times only: never the text.
            Log.Info($"improve: {text.Length} chars -> {output.Length} in {sw.ElapsedMilliseconds} ms" + (loaded ? "" : $" (loading took {loadMs} ms)"));
            return Writer.Clean(output, text);
        }
        finally
        {
            ScheduleUnload();
            Gate.Release();
        }
    }

    private static void Load()
    {
        if (!_nativeConfigured)
        {
            // CPU only, and llama.cpp's own console logging off.
            NativeLibraryConfig.All.WithCuda(false).WithVulkan(false).WithLogCallback((level, message) => { });
            _nativeConfigured = true;
        }
        var threads = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);
        _params = new ModelParams(ModelPath) { ContextSize = 2048, GpuLayerCount = 0, Threads = threads, BatchThreads = threads };
        _weights = LLamaWeights.LoadFromFile(_params);
    }

    private static void ScheduleUnload()
    {
        _unloadTimer ??= new Timer(_ => Unload());
        _unloadTimer.Change(Writer.UnloadAfter, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Frees the model's memory (about 1.2 GB). A rewrite under way keeps it; that rewrite schedules this again.</summary>
    public static void Unload()
    {
        if (!Gate.Wait(0)) return;
        try
        {
            if (_weights is null) return;
            _weights.Dispose();
            _weights = null;
            Log.Info("improve: model unloaded");
        }
        finally
        {
            Gate.Release();
        }
        GC.Collect();
    }

    /// <summary>Unloads and deletes the downloaded model.</summary>
    public static bool Delete()
    {
        CancelDownload();
        Unload();
        try
        {
            if (File.Exists(ModelPath)) File.Delete(ModelPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error(ex);
            return false;
        }
    }
}
