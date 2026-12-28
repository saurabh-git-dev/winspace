using System.Text;

namespace WinSpace.Core;

/// <summary>
/// WinSpace's own index of folder and file names, for drives and folders Windows' search index doesn't cover.
/// Kept compact: every name sits in one big string (separated by '\n'), with a start offset and a parent
/// number per entry, so 750,000 names take about 35 MB and a search is one fast scan of that string.
/// </summary>
public sealed class FileIndex
{
    public const int FileVersion = 2; // 2: remembers git repos
    public const int MaxEntries = 3_000_000;

    private readonly string _names;   // "\nname0\nname1\n…\n"
    private readonly int[] _start;     // where entry i's name starts in _names
    private readonly int[] _parent;    // parent entry, or -1 for a root (whose name is its full path)
    private readonly bool[] _isDir;
    private readonly HashSet<int> _repos;  // folders with a .git inside: git repositories

    public int Count => _start.Length;
    public int Folders { get; }
    public int Files => Count - Folders;
    public IReadOnlyList<string> Roots { get; }
    public DateTime BuiltUtc { get; }

    private FileIndex(string names, int[] start, int[] parent, bool[] isDir, HashSet<int> repos, IReadOnlyList<string> roots, DateTime builtUtc)
    {
        _repos = repos;
        _names = names;
        _start = start;
        _parent = parent;
        _isDir = isDir;
        Roots = roots;
        BuiltUtc = builtUtc;
        Folders = isDir.Count(d => d);
    }

    public static FileIndex Empty { get; } = new("\n", Array.Empty<int>(), Array.Empty<int>(), Array.Empty<bool>(), new HashSet<int>(), Array.Empty<string>(), DateTime.MinValue);

    public string Name(int i) => _names.Substring(_start[i], End(i) - _start[i]);

    private int End(int i) => (i + 1 < _start.Length ? _start[i + 1] : _names.Length) - 1;

    public bool IsDir(int i) => _isDir[i];

    /// <summary>Whether folder <paramref name="i"/> is a git repository (it holds a .git folder or file).</summary>
    public bool IsRepo(int i) => _repos.Contains(i);

    public int Repos => _repos.Count;

    public string FullPath(int i)
    {
        if (_parent[i] < 0) return Name(i);
        var parts = new List<string>();
        var at = i;
        while (_parent[at] >= 0)
        {
            parts.Add(Name(at));
            at = _parent[at];
        }
        var sb = new StringBuilder(Name(at).TrimEnd('\\'));
        for (var p = parts.Count - 1; p >= 0; p--) sb.Append('\\').Append(parts[p]);
        return sb.ToString();
    }

    private int Depth(int i)
    {
        var d = 0;
        for (var at = i; _parent[at] >= 0; at = _parent[at]) d++;
        return d;
    }

    /// <summary>
    /// Names containing every typed word (any case). Finds them all with one scan for the longest word,
    /// then keeps the likeliest: whole-name and word-start matches first, folders before files, shallow before deep.
    /// </summary>
    public IReadOnlyList<SearchItem> Search(string? query, int max = 60)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => !w.Contains('\n')).ToArray();
        if (words.Length == 0 || words.Sum(w => w.Length) < 2 || Count == 0) return Array.Empty<SearchItem>();
        var wild = Wildcard.Matcher(query);
        var key = wild is null ? words.OrderByDescending(w => w.Length).First() : Wildcard.LongestLiteral(query!);
        if (key.Length < 2) return Array.Empty<SearchItem>(); // "*" alone would list everything

        var hits = new List<(int Entry, int Score)>();
        var pos = 0;
        while (pos < _names.Length && hits.Count < 5000)
        {
            var at = _names.IndexOf(key, pos, StringComparison.OrdinalIgnoreCase);
            if (at < 0) break;
            var entry = EntryAt(at);
            var end = End(entry);
            if (entry >= 0 && _parent[entry] >= 0 && at + key.Length <= end)
            {
                if (wild is not null)
                {
                    if (wild(Name(entry))) hits.Add((entry, (_isDir[entry] ? 0 : 30) + Math.Min(Depth(entry), 9)));
                }
                else
                {
                    var name = _names.AsSpan(_start[entry], end - _start[entry]);
                    var all = true;
                    foreach (var w in words)
                        if (!name.Contains(w, StringComparison.OrdinalIgnoreCase)) { all = false; break; }
                    if (all) hits.Add((entry, Score(entry, name, words)));
                }
            }
            pos = entry >= 0 ? end + 1 : at + 1;
        }

        // Few or no exact matches for one word: look for near misses too, typos ("portk" for "Portal") then sound-alikes ("fone" for "Phone").
        if (wild is null && words.Length == 1 && hits.Count < 10 && words[0].Length >= Phonetic.MinLength)
        {
            var exact = hits.Select(h => h.Entry).ToHashSet();
            for (var entry = 0; entry < Count && hits.Count < 5000; entry++)
            {
                if (_parent[entry] < 0 || exact.Contains(entry)) continue;
                var name = _names.AsSpan(_start[entry], End(entry) - _start[entry]);
                // Sound-alikes for folders only: half a million file names give too many loose hits, too slowly.
                var near = Typo.Near(name, words[0]) ? 8 : _isDir[entry] && Phonetic.Near(name, words[0]) ? 9 : 0;
                if (near > 0) hits.Add((entry, (near + (_isDir[entry] ? 0 : 3)) * 10 + Math.Min(Depth(entry), 9)));
            }
        }

        return hits.OrderBy(h => h.Score).Take(max)
            .Select(h => new SearchItem(_isDir[h.Entry] ? SearchKind.Folder : SearchKind.File, Name(h.Entry), FullPath(h.Entry), SearchSource.Local)
                { IsRepo = _repos.Contains(h.Entry) })
            .ToList();
    }

    private int Score(int entry, ReadOnlySpan<char> name, string[] words)
    {
        var score = 0;
        foreach (var w in words)
        {
            var i = name.IndexOf(w, StringComparison.OrdinalIgnoreCase);
            if (i == 0) score += name.Length == w.Length ? 0 : 1;   // the whole name, or how it starts
            else if (!char.IsLetterOrDigit(name[i - 1])) score += 2; // starts a word: "my-repo"
            else score += 6;                                         // inside a word
        }
        if (!_isDir[entry]) score += 3;
        return score * 10 + Math.Min(Depth(entry), 9);
    }

    /// <summary>The entry whose name covers position <paramref name="at"/> of the name string.</summary>
    private int EntryAt(int at)
    {
        var i = Array.BinarySearch(_start, at);
        return i >= 0 ? i : ~i - 1;
    }

    // ---------------------------------------------------------------- building

    /// <summary>Folders not worth listing: build output, package caches, tool data, system folders.</summary>
    private static readonly HashSet<string> SkipNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".svn", ".hg", "obj", ".vs", ".idea", "__pycache__", "venv", ".venv", "site-packages",
        ".cache", "$RECYCLE.BIN", "System Volume Information", "_deps", "third_party", ".next", ".nuxt", ".gradle", ".m2",
        ".nuget", ".terraform", "CMakeFiles", ".pytest_cache", ".mypy_cache", "bower_components", "Pods", "DerivedData",
        "$WinREAgent", "Config.Msi", "Recovery", "WindowsApps", "WpSystem",
        "AppData", // programs' own data in every user folder: thousands of files nobody looks for
    };

    /// <summary>Right under a drive (C:\Windows, C:\Program Files...): Windows and installed programs. Apps come from the Start menu.</summary>
    private static readonly HashSet<string> SystemTop = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "PerfLogs", "Windows.old", "OneDriveTemp",
        "Intel", "AMD", "NVIDIA", "MSOCache", "inetpub", "Drivers", "XboxGames",
    };

    /// <summary>Whether to leave out folder <paramref name="name"/> found right under a drive root.</summary>
    public static bool SkipAtDriveRoot(string name) => SystemTop.Contains(name) || name.StartsWith('$');

    /// <summary>
    /// Whether a changed path is in a folder the index leaves out, so changes there (Windows and programs write
    /// in AppData and Program Files all the time) don't make it rebuild.
    /// </summary>
    public static bool InSkippedFolder(string path)
    {
        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 1; i < parts.Length - 1; i++) // the drive, then folders; the last part is the file itself
        {
            if (i == 1 && SkipAtDriveRoot(parts[i])) return true;
            if (SkipFolder(parts[i], Array.Empty<string>())) return true;
        }
        return false;
    }

    /// <summary>Inside a Unity project these are huge and generated.</summary>
    private static readonly string[] UnityGenerated = { "Library", "Temp", "Logs", "obj", "Build", "Builds" };

    /// <summary>Whether to leave out folder <paramref name="name"/>, given the names next to it.</summary>
    public static bool SkipFolder(string name, IReadOnlyCollection<string> siblings)
    {
        if (SkipNames.Contains(name)) return true;
        if (name.StartsWith('.') && name.Length > 1 && name != ".github" && name != ".vscode" && name != ".claude") return true;
        var unity = siblings.Contains("Assets", StringComparer.OrdinalIgnoreCase) && siblings.Contains("ProjectSettings", StringComparer.OrdinalIgnoreCase);
        if (unity && UnityGenerated.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;
        var dotnet = siblings.Any(s => s.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase));
        if (dotnet && name.Equals("bin", StringComparison.OrdinalIgnoreCase)) return true;
        var rust = siblings.Contains("Cargo.toml", StringComparer.OrdinalIgnoreCase);
        if (rust && name.Equals("target", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// Walks each root. <paramref name="list"/> returns a folder's entries (name, is-folder), or nothing if it
    /// can't be read. Stops early (returning what it has) if <paramref name="cancel"/> says so.
    /// </summary>
    public static FileIndex Build(IEnumerable<string> roots, Func<string, IEnumerable<(string Name, bool IsDir)>> list, Func<bool>? cancel = null)
    {
        var names = new StringBuilder("\n");
        var start = new List<int>();
        var parent = new List<int>();
        var isDir = new List<bool>();
        var rootList = new List<string>();
        var repos = new HashSet<int>();

        int Add(string name, int par, bool dir)
        {
            start.Add(names.Length);
            names.Append(name).Append('\n');
            parent.Add(par);
            isDir.Add(dir);
            return start.Count - 1;
        }

        foreach (var root in Distinct(roots))
        {
            rootList.Add(root);
            var stack = new Stack<(int Entry, string Path)>();
            stack.Push((Add(root, -1, true), root));
            while (stack.Count > 0 && start.Count < MaxEntries)
            {
                if (cancel?.Invoke() == true) return Make();
                var (entry, path) = stack.Pop();
                List<(string Name, bool IsDir)> children;
                try
                {
                    children = list(path).Where(c => !c.Name.Contains('\n')).ToList();
                }
                catch (Exception)
                {
                    continue; // unreadable folder
                }
                var siblingNames = children.Select(c => c.Name).ToList();
                if (siblingNames.Contains(".git", StringComparer.OrdinalIgnoreCase)) repos.Add(entry); // folder or worktree file
                foreach (var (name, dir) in children)
                {
                    if (name.Equals(".git", StringComparison.OrdinalIgnoreCase)) continue; // git's own: never a result
                    if (dir && (SkipFolder(name, siblingNames) || (path.Length <= 3 && SkipAtDriveRoot(name)))) continue;
                    var child = Add(name, entry, dir);
                    if (dir) stack.Push((child, Path.Combine(path, name)));
                    if (start.Count >= MaxEntries) break;
                }
            }
        }
        return Make();

        FileIndex Make() => new(names.ToString(), start.ToArray(), parent.ToArray(), isDir.ToArray(), repos, rootList, DateTime.UtcNow);
    }

    /// <summary>Roots without duplicates or ones inside another root.</summary>
    public static List<string> Distinct(IEnumerable<string> roots)
    {
        var list = roots.Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Length > 3 ? r.TrimEnd('\\') : r)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return list.Where(r => !list.Any(o => !ReferenceEquals(o, r) &&
            r.StartsWith(o.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))).ToList();
    }

    // ---------------------------------------------------------------- saving, so it's ready at startup

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        using (var w = new BinaryWriter(File.Create(tmp), Encoding.UTF8))
        {
            w.Write(FileVersion);
            w.Write(BuiltUtc.Ticks);
            w.Write(Roots.Count);
            foreach (var r in Roots) w.Write(r);
            w.Write(_names);
            w.Write(Count);
            for (var i = 0; i < Count; i++)
            {
                w.Write(_start[i]);
                w.Write(_parent[i]);
                w.Write(_isDir[i]);
            }
            w.Write(_repos.Count);
            foreach (var repo in _repos) w.Write(repo);
        }
        File.Move(tmp, file, overwrite: true);
    }

    /// <summary>Reads a saved index; null if it's missing, damaged or from another version.</summary>
    public static FileIndex? Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var r = new BinaryReader(File.OpenRead(file), Encoding.UTF8);
            if (r.ReadInt32() != FileVersion) return null;
            var built = new DateTime(r.ReadInt64(), DateTimeKind.Utc);
            var roots = new List<string>();
            for (var n = r.ReadInt32(); n > 0; n--) roots.Add(r.ReadString());
            var names = r.ReadString();
            var count = r.ReadInt32();
            if (count < 0 || count > MaxEntries) return null;
            var start = new int[count];
            var parent = new int[count];
            var isDir = new bool[count];
            for (var i = 0; i < count; i++)
            {
                start[i] = r.ReadInt32();
                parent[i] = r.ReadInt32();
                isDir[i] = r.ReadBoolean();
            }
            var repos = new HashSet<int>();
            for (var n = r.ReadInt32(); n > 0; n--)
            {
                var repo = r.ReadInt32();
                if (repo >= 0 && repo < count) repos.Add(repo);
            }
            return new FileIndex(names, start, parent, isDir, repos, roots, built);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
