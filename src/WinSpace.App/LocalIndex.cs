using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// Keeps WinSpace's own <see cref="FileIndex"/> current: loads the saved copy at once, rebuilds it in the
/// background (low priority) when it's old or the folders changed, and again a while after files change.
/// </summary>
internal sealed class LocalIndex : IDisposable
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(6);
    private static readonly TimeSpan QuietBeforeRebuild = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan MinBetweenRebuilds = TimeSpan.FromMinutes(10);

    private readonly string _file;
    private readonly Func<IReadOnlyList<string>> _roots;
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Timer _timer;
    private readonly object _lock = new();
    private volatile FileIndex _index = FileIndex.Empty;
    private Thread? _builder;
    private bool _dirty;
    private DateTime _lastBuildUtc = DateTime.MinValue;
    private DateTime _lastChangeUtc = DateTime.MinValue;
    private bool _disposed;

    public FileIndex Current => _index;

    public LocalIndex(string file, Func<IReadOnlyList<string>> roots)
    {
        _file = file;
        _roots = roots;
        _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(3), TimeSpan.FromMinutes(1));
        var saved = FileIndex.Load(file);
        if (saved is not null)
        {
            _index = saved;
            _lastBuildUtc = saved.BuiltUtc;
            Log.Info($"local index: loaded {saved.Folders} folders and {saved.Files} files");
        }
    }

    /// <summary>The folder list changed (settings saved): rebuild if it's different.</summary>
    public void RootsMayHaveChanged() => ThreadPool.QueueUserWorkItem(_ => Tick());

    /// <summary>Rebuild now, in the background.</summary>
    public void RebuildSoon() => ThreadPool.QueueUserWorkItem(_ => StartBuild(FileIndex.Distinct(_roots().Where(Directory.Exists))));

    private void Tick()
    {
        if (_disposed) return;
        var roots = FileIndex.Distinct(_roots().Where(Directory.Exists));
        var sameRoots = roots.SequenceEqual(_index.Roots, StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;
        var due = !sameRoots
                  || now - _lastBuildUtc > MaxAge
                  || (_dirty && now - _lastChangeUtc > QuietBeforeRebuild && now - _lastBuildUtc > MinBetweenRebuilds);
        if (due) StartBuild(roots);
        if (!sameRoots || _watchers.Count == 0) Watch(roots);
    }

    /// <summary>For snapshot mode and timing: build now and wait.</summary>
    public void BuildNow()
    {
        var roots = FileIndex.Distinct(_roots().Where(Directory.Exists));
        StartBuild(roots)?.Join();
    }

    private Thread? StartBuild(List<string> roots)
    {
        lock (_lock)
        {
            if (_builder is { IsAlive: true }) return _builder;
            _dirty = false;
            _builder = new Thread(() => Build(roots)) { IsBackground = true, Name = "local-index", Priority = ThreadPriority.BelowNormal };
            _builder.Start();
            return _builder;
        }
    }

    private void Build(List<string> roots)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            var index = roots.Count == 0 ? FileIndex.Empty : FileIndex.Build(roots, List, () => _disposed);
            if (_disposed) return;
            _index = index;
            _lastBuildUtc = DateTime.UtcNow;
            index.Save(_file);
            Log.Info($"local index: {index.Folders} folders and {index.Files} files in {string.Join(", ", roots)}, built in {sw.ElapsedMilliseconds} ms");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint, // hidden ones are sorted out below
    };

    /// <summary>A folder's entries, leaving out hidden ones except .git (which marks a git repository).</summary>
    private static IEnumerable<(string Name, bool IsDir)> List(string path)
    {
        foreach (var e in new DirectoryInfo(path).EnumerateFileSystemInfos("*", Options))
        {
            if ((e.Attributes & FileAttributes.Hidden) != 0 && !e.Name.Equals(".git", StringComparison.OrdinalIgnoreCase)) continue;
            yield return (e.Name, (e.Attributes & FileAttributes.Directory) != 0);
        }
    }

    /// <summary>Notice new, deleted and renamed files, to rebuild a little later (never on every change).</summary>
    private void Watch(List<string> roots)
    {
        lock (_lock)
        {
            foreach (var w in _watchers) w.Dispose();
            _watchers.Clear();
            foreach (var root in roots)
            {
                try
                {
                    var w = new FileSystemWatcher(root)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                        InternalBufferSize = 64 * 1024,
                    };
                    w.Created += (_, e) => Changed(e.FullPath);
                    w.Deleted += (_, e) => Changed(e.FullPath);
                    w.Renamed += (_, e) => Changed(e.FullPath);
                    w.Error += (_, _) => Changed(root);
                    w.EnableRaisingEvents = true;
                    _watchers.Add(w);
                }
                catch (Exception ex)
                {
                    Log.Info($"local index: can't watch {root} ({ex.Message})");
                }
            }
        }
    }

    private void Changed(string path)
    {
        // Build output and package folders change all the time and aren't indexed anyway.
        if (SearchFilters.IsNoise(path) || FileIndex.InSkippedFolder(path)) return;
        _dirty = true;
        _lastChangeUtc = DateTime.UtcNow;
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        lock (_lock)
        {
            foreach (var w in _watchers) w.Dispose();
            _watchers.Clear();
        }
    }
}
