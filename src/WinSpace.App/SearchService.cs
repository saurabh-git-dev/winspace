using System;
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
/// PC-wide search for the quick bar menu, in stages:
/// 1. instant, from memory: your saved projects and folders, Start-menu apps, recently opened files;
/// 2. a moment later: files and folders from Windows' search index, added under the instant results.
/// Each new keystroke starts a new search; late answers to an old one are dropped.
/// Picks are remembered (with what you typed) and lift those results next time.
/// </summary>
internal sealed class SearchService : IDisposable
{
    private const int IndexDelayMs = 60;   // wait for a pause in typing before asking the index
    private const int IndexTop = 80;       // ask for more than we show: noise folders are filtered out after
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(10);

    private readonly Dispatcher _ui;
    private readonly Func<AppConfig> _config;
    private readonly Func<IReadOnlyList<SearchItem>> _saved;
    private readonly string _historyFile;
    private readonly SearchSession _session = new();
    private readonly object _indexLock = new();
    private readonly Timer _refresh;
    private IReadOnlyList<SearchItem> _apps = Array.Empty<SearchItem>();
    private IReadOnlyList<SearchItem> _recent = Array.Empty<SearchItem>();
    private dynamic? _connection;
    private bool _indexBroken;
    private DispatcherTimer? _saveTimer;

    public SearchHistory History { get; }

    public SearchService(Dispatcher ui, Func<AppConfig> config, Func<IReadOnlyList<SearchItem>> saved, string historyFile)
    {
        _ui = ui;
        _config = config;
        _saved = saved;
        _historyFile = historyFile;
        History = SearchHistory.Load(historyFile);
        _refresh = new Timer(_ => LoadInBackground(), null, TimeSpan.FromSeconds(1), RefreshEvery);
        Local = new LocalIndex(Path.Combine(Path.GetDirectoryName(historyFile)!, "file-index.bin"), LocalRoots);
    }

    private bool _demo;

    /// <summary>For the pictures in docs/: only these apps and recent files, and no files from this PC.</summary>
    public void UseDemoSources(IReadOnlyList<SearchItem> apps, IReadOnlyList<SearchItem> recent)
    {
        _demo = true;
        _refresh.Change(Timeout.Infinite, Timeout.Infinite);
        _apps = apps;
        _recent = recent;
    }

    /// <summary>WinSpace's own index of the other drives (and any extra folders you listed).</summary>
    public LocalIndex Local { get; }

    private bool IndexOn => _config().Search.Files && !_indexBroken;

    private bool LocalOn => _config().Search.Files && _config().Search.OwnIndex;

    /// <summary>
    /// Every fixed drive, the Windows one too (Windows' own index misses folders like C:\code, and can't match typos),
    /// plus your extra folders. System and program folders are left out while walking.
    /// </summary>
    private IReadOnlyList<string> LocalRoots()
    {
        if (!LocalOn) return Array.Empty<string>();
        var drives = DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => d.Name);
        var extra = _config().Search.Folders.Select(LaunchPlanner.Expand);
        return drives.Concat(extra).ToList();
    }

    /// <summary>
    /// Searches. <paramref name="show"/> runs on the UI thread with the arranged results and whether slower
    /// results are still coming; it's called right away and again when they arrive.
    /// </summary>
    public void Search(string query, Action<IReadOnlyList<(RankedItem Result, string Section)>, bool> show)
    {
        query = query.Trim();
        var worthIt = !_demo && SearchFilters.IndexQuery(query, IndexTop) is not null; // at least 2 characters
        var slow = new List<SearchSource>();
        if (worthIt && LocalOn && Local.Current.Count > 0) slow.Add(SearchSource.Local);
        if (worthIt && IndexOn) slow.Add(SearchSource.Index);
        var gen = _session.Start(query, slow);
        _session.Add(gen, SearchSource.Saved, _saved());
        _session.Add(gen, SearchSource.Apps, _apps);
        _session.Add(gen, SearchSource.Recent, _recent);
        show(Arrange(query), _session.Pending.Count > 0);

        // Our own index: a few milliseconds, so no waiting for a pause in typing; off the UI thread all the same.
        if (slow.Contains(SearchSource.Local))
        {
            var index = Local.Current;
            _ = Task.Run(() =>
            {
                if (gen != _session.Generation) return;
                IReadOnlyList<SearchItem> found;
                try
                {
                    found = index.Search(query, Listing(query) ? SearchLayout.ListingLimit : 60);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                    found = Array.Empty<SearchItem>();
                }
                _ = _ui.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    if (!_session.Add(gen, SearchSource.Local, found)) return;
                    show(Arrange(query), _session.Pending.Count > 0);
                });
            });
        }
        if (!slow.Contains(SearchSource.Index)) return;

        _ = Task.Run(async () =>
        {
            await Task.Delay(IndexDelayMs);
            if (gen != _session.Generation) return; // you kept typing
            var found = QueryIndex(query, gen);
            _ = _ui.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (!_session.Add(gen, SearchSource.Index, found)) return;
                show(Arrange(query), _session.Pending.Count > 0);
            });
        });
    }

    private IReadOnlyList<(RankedItem, string)> Arrange(string query)
    {
        var ranked = SearchRanker.Rank(_session.All, query, History, DateTime.UtcNow);
        Found = ranked.Count;
        return SearchLayout.Arrange(ranked, Listing(query));
    }

    /// <summary>A pattern like "*.mp4" or "report*2024": a listing, shown in full rather than the top few.</summary>
    private static bool Listing(string query) => Wildcard.Matcher(query) is not null;

    /// <summary>How many results the last arranged search found, before the menu kept the top few of each kind.</summary>
    public int Found { get; private set; }

    /// <summary>Remember a pick, saved a moment later (one write for a burst of picks).</summary>
    public void RecordPick(SearchItem item, string query)
    {
        History.Record(item.Key, query, DateTime.UtcNow);
        _saveTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => SaveNow(), _ui);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void ClearHistory()
    {
        History.Clear();
        SaveNow();
    }

    private void SaveNow()
    {
        _saveTimer?.Stop();
        try
        {
            History.Save(_historyFile);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    // ---------------------------------------------------------------- slow source: Windows' search index

    /// <summary>Where file search looks: your user folders, your saved projects and folders, and any extra ones you listed.</summary>
    private IEnumerable<string> SearchFolders()
    {
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var known = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(user, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetEnvironmentVariable("OneDrive") ?? "",
        };
        var saved = _saved().Where(i => i.Kind is SearchKind.Project or SearchKind.Folder).Select(i => i.Path);
        var extra = _config().Search.Folders.Select(LaunchPlanner.Expand);
        return known.Concat(saved).Concat(extra).Where(Directory.Exists);
    }

    private IReadOnlyList<SearchItem> QueryIndex(string query, int gen)
    {
        var sql = SearchFilters.IndexQuery(query, Listing(query) ? SearchLayout.ListingLimit : IndexTop, SearchFolders());
        if (sql is null) return Array.Empty<SearchItem>();
        var results = new List<SearchItem>();
        lock (_indexLock) // one query at a time; a newer search simply waits its turn
        {
            if (gen != _session.Generation) return results;
            var sw = Stopwatch.StartNew();
            try
            {
                _connection ??= OpenIndex();
                var rs = _connection.Execute(sql);
                try
                {
                    while (!(bool)rs.EOF)
                    {
                        var path = rs.Fields.Item(0).Value as string;
                        var name = rs.Fields.Item(1).Value as string;
                        var type = rs.Fields.Item(2).Value as string;
                        if (!string.IsNullOrEmpty(path) && !SearchFilters.IsNoise(path))
                        {
                            var kind = string.Equals(type, "Directory", StringComparison.OrdinalIgnoreCase) ? SearchKind.Folder : SearchKind.File;
                            results.Add(new SearchItem(kind, string.IsNullOrEmpty(name) ? Path.GetFileName(path) : name, path, SearchSource.Index));
                        }
                        rs.MoveNext();
                    }
                }
                finally
                {
                    rs.Close();
                }
                if (sw.ElapsedMilliseconds > 400) Log.Info($"search: index took {sw.ElapsedMilliseconds} ms"); // never what you typed
            }
            catch (Exception ex)
            {
                Log.Info($"search: Windows index unavailable ({ex.Message}); file results are off until restart");
                _indexBroken = true;
                _connection = null;
            }
        }
        return results;
    }

    private static dynamic OpenIndex()
    {
        var type = Type.GetTypeFromProgID("ADODB.Connection") ?? throw new InvalidOperationException("ADODB is not available");
        dynamic connection = Activator.CreateInstance(type)!;
        connection.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
        return connection;
    }

    // ---------------------------------------------------------------- fast sources, loaded in the background

    /// <summary>For snapshot mode and timing: load the fast sources now and wait for them.</summary>
    public void LoadNow()
    {
        var t = LoadInBackground();
        t.Join();
    }

    /// <summary>Reads Start-menu apps and recent files on a background thread (COM needs an STA thread).</summary>
    private Thread LoadInBackground()
    {
        lock (_loadLock)
        {
            if (_loader is { IsAlive: true }) return _loader; // one load at a time; join the running one
            _loader = StartLoad();
            return _loader;
        }
    }

    private readonly object _loadLock = new();
    private Thread? _loader;

    private Thread StartLoad()
    {
        var t = new Thread(() =>
        {
            try
            {
                var sw = Stopwatch.StartNew();
                _apps = LoadApps();
                _recent = LoadRecent();
                Log.Info($"search: {_apps.Count} apps and {_recent.Count} recent items loaded in {sw.ElapsedMilliseconds} ms");
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        })
        { IsBackground = true, Name = "search-load" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return t;
    }

    /// <summary>Everything in the Start menu's All apps list, Store apps included.</summary>
    private static IReadOnlyList<SearchItem> LoadApps()
    {
        var list = new List<SearchItem>();
        var type = Type.GetTypeFromProgID("Shell.Application");
        if (type is null) return list;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic folder = shell.NameSpace("shell:AppsFolder");
        foreach (dynamic item in folder.Items())
        {
            string name = item.Name;
            string id = item.Path;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) continue;
            if (IsClutter(name, id)) continue;
            list.Add(new SearchItem(SearchKind.App, name, id, SearchSource.Apps) { Target = @"shell:AppsFolder\" + id });
        }
        return list;
    }

    private static bool IsClutter(string name, string id) =>
        name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) ||
        id.EndsWith(".url", StringComparison.OrdinalIgnoreCase) ||
        id.EndsWith(".chm", StringComparison.OrdinalIgnoreCase) ||
        id.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
        id.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ||
        id.StartsWith("http", StringComparison.OrdinalIgnoreCase);

    /// <summary>Files and folders you opened lately (Windows' Recent list), newest first.</summary>
    private static IReadOnlyList<SearchItem> LoadRecent()
    {
        var list = new List<SearchItem>();
        var recent = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        if (!Directory.Exists(recent)) return list;
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type is null) return list;
        dynamic shell = Activator.CreateInstance(type)!;
        var links = new DirectoryInfo(recent).GetFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc).Take(300);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in links)
        {
            try
            {
                string target = shell.CreateShortcut(link.FullName).TargetPath;
                if (string.IsNullOrWhiteSpace(target) || !seen.Add(target) || SearchFilters.IsNoise(target)) continue;
                if (Directory.Exists(target))
                    list.Add(new SearchItem(SearchKind.Folder, Path.GetFileName(target.TrimEnd('\\')) is { Length: > 0 } n ? n : target, target, SearchSource.Recent));
                else if (File.Exists(target))
                    list.Add(new SearchItem(SearchKind.File, Path.GetFileName(target), target, SearchSource.Recent));
            }
            catch (Exception)
            {
                // a broken shortcut: skip it
            }
        }
        return list;
    }

    public void Dispose()
    {
        _refresh.Dispose();
        Local.Dispose();
        SaveNow();
    }
}
