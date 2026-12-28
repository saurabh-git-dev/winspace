using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// Talks to Harper (Tools\harper-ls.exe), the offline grammar checker, through its language-server interface
/// over a private pipe. Harper runs hidden, starts on first use and is restarted if it stops.
/// </summary>
internal sealed class HarperClient : IDisposable
{
    public static string ExePath => Path.Combine(AppContext.BaseDirectory, "Tools", "harper-ls.exe");
    public static bool IsAvailable => File.Exists(ExePath);

    private readonly SemaphoreSlim _startGate = new(1, 1);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonNode?>> _requests = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonArray>> _diagnostics = new();
    private Process? _process;
    private int _nextId;
    private int _docNumber;

    public async Task<IReadOnlyList<GrammarFinding>> CheckAsync(string text, int timeoutMs = 2500)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(text)) return Array.Empty<GrammarFinding>();
        try
        {
            using var cancel = new CancellationTokenSource(timeoutMs);
            await EnsureStartedAsync(cancel.Token);

            var uri = $"file:///winspace/check-{Interlocked.Increment(ref _docNumber)}.txt";
            var published = new TaskCompletionSource<JsonArray>(TaskCreationOptions.RunContinuationsAsynchronously);
            _diagnostics[uri] = published;
            await NotifyAsync("textDocument/didOpen", new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = uri, ["languageId"] = "plaintext", ["version"] = 1, ["text"] = text },
            });

            JsonArray diagnostics;
            try
            {
                diagnostics = await published.Task.WaitAsync(cancel.Token);
            }
            finally
            {
                _diagnostics.TryRemove(uri, out _);
            }

            var findings = new List<GrammarFinding>();
            foreach (var d in diagnostics.OfType<JsonObject>())
            {
                var (start, end) = RangeOf(text, d["range"]);
                var rule = d["code"]?.ToString() ?? d["source"]?.ToString() ?? "";
                var suggestions = await SuggestionsAsync(uri, text, d, start, end, cancel.Token);
                findings.Add(new GrammarFinding(start, end - start, d["message"]?.ToString() ?? "", suggestions, rule));
            }

            await NotifyAsync("textDocument/didClose", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } });
            return findings;
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            Log.Info("grammar check: Harper did not answer in time");
            return Array.Empty<GrammarFinding>();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Stop();
            return Array.Empty<GrammarFinding>();
        }
    }

    /// <summary>Harper puts its replacements in "code actions" for each finding.</summary>
    private async Task<IReadOnlyList<string>> SuggestionsAsync(string uri, string text, JsonObject diagnostic, int start, int end, CancellationToken cancel)
    {
        var result = await RequestAsync("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["range"] = diagnostic["range"]!.DeepClone(),
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray(diagnostic.DeepClone()) },
        }, cancel);

        var list = new List<string>();
        foreach (var action in (result as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            var changes = action["edit"]?["changes"]?[uri] as JsonArray
                          ?? (action["edit"]?["documentChanges"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault()?["edits"] as JsonArray;
            if (changes is null || changes.Count != 1 || changes[0] is not JsonObject edit) continue;
            var (s, e) = RangeOf(text, edit["range"]);
            if (s != start || e != end) continue; // only replacements of exactly this spot
            var replacement = edit["newText"]?.ToString();
            if (replacement is not null && !list.Contains(replacement)) list.Add(replacement);
        }
        return list;
    }

    private static (int Start, int End) RangeOf(string text, JsonNode? range)
    {
        int Off(JsonNode? p) => TextPositions.OffsetOf(text, (int?)p?["line"] ?? 0, (int?)p?["character"] ?? 0);
        var start = Off(range?["start"]);
        var end = Math.Max(start, Off(range?["end"]));
        return (start, end);
    }

    // ------------------------------------------------------------------ process and protocol

    private async Task EnsureStartedAsync(CancellationToken cancel)
    {
        if (_process is { HasExited: false }) return;
        await _startGate.WaitAsync(cancel);
        try
        {
            if (_process is { HasExited: false }) return;
            var psi = new ProcessStartInfo(ExePath, "--stdio")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            var process = Process.Start(psi) ?? throw new InvalidOperationException("Harper did not start");
            _process = process;
            _ = Task.Run(() => ReadLoopAsync(process));
            _ = Task.Run(async () => { try { while (await process.StandardError.ReadLineAsync() is not null) { } } catch { } });

            await RequestAsync("initialize", new JsonObject
            {
                ["processId"] = Environment.ProcessId,
                ["rootUri"] = null,
                ["capabilities"] = new JsonObject
                {
                    ["textDocument"] = new JsonObject
                    {
                        ["publishDiagnostics"] = new JsonObject(),
                        ["codeAction"] = new JsonObject(),
                    },
                    ["workspace"] = new JsonObject { ["configuration"] = true },
                },
                ["initializationOptions"] = Settings(),
            }, cancel);
            await NotifyAsync("initialized", new JsonObject());
            await NotifyAsync("workspace/didChangeConfiguration", new JsonObject { ["settings"] = new JsonObject { ["harper-ls"] = Settings() } });
        }
        finally
        {
            _startGate.Release();
        }
    }

    /// <summary>Harper's own spell check is off: WinSpace's speller handles words.</summary>
    private static JsonObject Settings() => new()
    {
        ["linters"] = new JsonObject { ["SpellCheck"] = false, ["SentenceCapitalization"] = true },
        ["diagnosticSeverity"] = "hint",
        ["dialect"] = "American",
    };

    private async Task ReadLoopAsync(Process process)
    {
        var stream = process.StandardOutput.BaseStream;
        try
        {
            while (await LspFraming.ReadAsync(stream) is { } json)
            {
                if (JsonNode.Parse(json) is not JsonObject msg) continue;
                var method = msg["method"]?.ToString();
                var hasId = msg.TryGetPropertyValue("id", out var idNode) && idNode is not null;

                if (method is null && hasId && _requests.TryRemove((int)idNode!, out var pending))
                {
                    if (msg["error"] is { } error) pending.TrySetException(new InvalidOperationException(error.ToJsonString()));
                    else pending.TrySetResult(msg["result"]);
                }
                else if (method == "textDocument/publishDiagnostics")
                {
                    var uri = msg["params"]?["uri"]?.ToString();
                    if (uri is not null && _diagnostics.TryGetValue(uri, out var waiting))
                        waiting.TrySetResult(msg["params"]?["diagnostics"] as JsonArray ?? new JsonArray());
                }
                else if (method is not null && hasId)
                {
                    // A question from Harper (e.g. "workspace/configuration"): answer so it doesn't wait.
                    JsonNode? result = null;
                    if (method == "workspace/configuration")
                    {
                        var count = (msg["params"]?["items"] as JsonArray)?.Count ?? 1;
                        result = new JsonArray(Enumerable.Range(0, count).Select(_ => (JsonNode?)Settings()).ToArray());
                    }
                    await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = idNode!.DeepClone(), ["result"] = result });
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
        foreach (var r in _requests.Values) r.TrySetException(new IOException("Harper stopped"));
        _requests.Clear();
    }

    private async Task<JsonNode?> RequestAsync(string method, JsonObject parameters, CancellationToken cancel)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _requests[id] = tcs;
        await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters });
        try
        {
            return await tcs.Task.WaitAsync(cancel);
        }
        finally
        {
            _requests.TryRemove(id, out _);
        }
    }

    private Task NotifyAsync(string method, JsonObject parameters) =>
        SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters });

    private async Task SendAsync(JsonObject message)
    {
        var process = _process ?? throw new InvalidOperationException("Harper is not running");
        var bytes = LspFraming.Encode(message.ToJsonString());
        await _writeGate.WaitAsync();
        try
        {
            var stdin = process.StandardInput.BaseStream;
            await stdin.WriteAsync(bytes);
            await stdin.FlushAsync();
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>Ends the helper process; the next check starts it again.</summary>
    public void Stop()
    {
        try
        {
            if (_process is { HasExited: false } p) p.Kill();
        }
        catch
        {
            // already gone
        }
        _process?.Dispose();
        _process = null;
    }

    public void Dispose() => Stop();
}
