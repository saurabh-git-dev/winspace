using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// Keeps the git marks on your projects and folders current, without polling hard:
/// <list type="bullet">
/// <item>each repo is watched: when you save a file, commit, switch branch, pull or push, just that repo is
///   checked again about two seconds after things go quiet;</item>
/// <item>a full check every 5 minutes catches anything the watchers missed (and remote changes after a fetch);</item>
/// <item>opening the panel or menu checks again if the last full check is over 15 seconds old.</item>
/// </list>
/// Results are cached by folder, so tiles rebuilt by a settings reload get their mark straight away.
/// It only reads: git runs with optional locks off, so it never gets in the way of your own git commands.
/// </summary>
internal sealed class GitWatcher : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MinGap = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);
    private const int TimeoutMs = 10_000;

    private readonly Dispatcher _ui;
    private readonly Func<IReadOnlyList<TileViewModel>> _tiles;
    private readonly ConcurrentDictionary<string, GitStatus?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _dirty = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _checkLock = new();
    private readonly Timer _timer;
    private readonly Timer _settle;
    private readonly string? _git;
    private int _running;
    private DateTime _lastRun = DateTime.MinValue;
    private bool _disposed;

    /// <param name="tiles">Your saved projects and folders; the ones that are git repos get a mark.</param>
    public GitWatcher(Dispatcher ui, Func<IReadOnlyList<TileViewModel>> tiles)
    {
        _ui = ui;
        _tiles = tiles;
        _git = FindGit();
        if (_git is null) Log.Info("git not found: git marks are off");
        _timer = new Timer(_ => Refresh(force: true), null, TimeSpan.FromSeconds(3), Every);
        _settle = new Timer(_ => CheckSettled(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    /// <summary>The last known state of a folder (null: not a repo, or not checked yet).</summary>
    public GitStatus? Cached(string folder) => _cache.TryGetValue(folder, out var s) ? s : null;

    /// <summary>Puts cached results on freshly built tiles (call after the tiles are rebuilt).</summary>
    public void ApplyCached()
    {
        foreach (var tile in _tiles())
            if (_cache.TryGetValue(tile.Path, out var status)) tile.Git = status;
    }

    /// <summary>Checks every repo again, unless a full check ran very recently.</summary>
    public void Refresh(bool force = false)
    {
        if (_git is null || _disposed) return;
        if (!force && DateTime.UtcNow - _lastRun < MinGap) return;
        if (Interlocked.Exchange(ref _running, 1) == 1) return;
        _lastRun = DateTime.UtcNow;
        _ui.BeginInvoke(() =>
        {
            var folders = Folders();
            Task.Run(() =>
            {
                try
                {
                    foreach (var folder in folders) CheckOne(folder);
                    Watch(folders);
                    _ui.BeginInvoke(ApplyCached);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
                finally
                {
                    Interlocked.Exchange(ref _running, 0);
                }
            });
        });
    }

    private List<string> Folders() =>
        _tiles().Select(t => t.Path).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>For snapshot mode: check every project now, on this thread, and update the tiles.</summary>
    public void CheckNow()
    {
        if (_git is null) return;
        foreach (var folder in Folders()) CheckOne(folder);
        ApplyCached();
    }

    private void CheckOne(string folder)
    {
        lock (_checkLock) // one git at a time
        {
            var status = GitStatus.IsRepo(folder, Directory.Exists, File.Exists) ? Check(folder) : null;
            var had = _cache.TryGetValue(folder, out var old);
            _cache[folder] = status;
            if (had && old != status)
                Log.Info($"git: {Path.GetFileName(folder.TrimEnd('\\'))}: {old?.Describe() ?? "no status"} -> {status?.Describe() ?? "no status"}");
        }
    }

    // ---------------------------------------------------------------- watching repos for changes

    /// <summary>Watches each repo (and stops watching ones no longer saved or no longer repos).</summary>
    private void Watch(List<string> folders)
    {
        var repos = folders.Where(f => _cache.TryGetValue(f, out var s) && s is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (_watchers)
        {
            foreach (var gone in _watchers.Keys.Where(k => !repos.Contains(k)).ToList())
            {
                _watchers[gone].Dispose();
                _watchers.Remove(gone);
            }
            foreach (var repo in repos.Where(r => !_watchers.ContainsKey(r)))
            {
                try
                {
                    var w = new FileSystemWatcher(repo)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                        InternalBufferSize = 64 * 1024,
                    };
                    FileSystemEventHandler changed = (_, e) => Changed(repo, e.FullPath);
                    w.Changed += changed;
                    w.Created += changed;
                    w.Deleted += changed;
                    w.Renamed += (_, e) => Changed(repo, e.FullPath);
                    w.Error += (_, _) => _dirty[repo] = DateTime.UtcNow; // too many changes at once: just check
                    w.EnableRaisingEvents = true;
                    _watchers[repo] = w;
                }
                catch (Exception ex)
                {
                    Log.Info($"git: can't watch {repo} ({ex.Message})");
                }
            }
        }
    }

    private void Changed(string repo, string path)
    {
        if (!GitChange.Matters(repo, path)) return;
        _dirty[repo] = DateTime.UtcNow; // checked once things have been quiet for a moment
    }

    /// <summary>Every second: check repos whose changes have settled.</summary>
    private void CheckSettled()
    {
        if (_disposed || _git is null || _dirty.IsEmpty) return;
        var now = DateTime.UtcNow;
        var ready = _dirty.Where(d => now - d.Value >= Quiet).Select(d => d.Key).ToList();
        if (ready.Count == 0) return;
        foreach (var repo in ready)
        {
            _dirty.TryRemove(repo, out _);
            CheckOne(repo);
        }
        _ui.BeginInvoke(ApplyCached);
    }

    // ---------------------------------------------------------------- running git

    private GitStatus? Check(string folder)
    {
        try
        {
            var psi = new ProcessStartInfo(_git!)
            {
                WorkingDirectory = folder,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            // Untracked files one by one (like git apps count them); git still stops at nested repos and
            // worktrees, which Parse then leaves out.
            foreach (var a in new[] { "--no-optional-locks", "status", "--porcelain=v1", "--branch", "--untracked-files=all" }) psi.ArgumentList.Add(a);
            psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
            using var p = Process.Start(psi);
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(TimeoutMs))
            {
                try { p.Kill(); } catch { }
                Log.Info($"git status timed out in {folder}");
                return null;
            }
            return p.ExitCode == 0
                ? GitStatus.Parse(output.Result, rel => GitStatus.IsRepo(Path.Combine(folder, rel.TrimEnd('/').Replace('/', '\\')), Directory.Exists, File.Exists))
                : null;
        }
        catch (Exception ex)
        {
            Log.Info($"git status failed in {folder}: {ex.Message}");
            return null;
        }
    }

    private static string? FindGit()
    {
        var onPath = LaunchPlanner.ResolveOnPath("git.exe", LaunchPlanner.PathDirectories(), File.Exists);
        if (onPath is not null) return onPath;
        foreach (var root in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("LOCALAPPDATA") + "\\Programs" })
        {
            if (string.IsNullOrEmpty(root)) continue;
            var candidate = Path.Combine(root, "Git", "cmd", "git.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        _settle.Dispose();
        lock (_watchers)
        {
            foreach (var w in _watchers.Values) w.Dispose();
            _watchers.Clear();
        }
    }
}
