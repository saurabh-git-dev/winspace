using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class FileIndexTests
{
    /// <summary>A pretend drive: folder path → its entries.</summary>
    private static readonly Dictionary<string, (string, bool)[]> Disk = new(StringComparer.OrdinalIgnoreCase)
    {
        [@"D:\"] = new[] { ("Work", true), ("Clients", true), ("notes.txt", false) },
        [@"D:\Work"] = new[] { ("winspace", true), ("Reports", true), ("old-reports.zip", false) },
        [@"D:\Work\winspace"] = new[] { ("src", true), ("node_modules", true), ("WinSpace.slnx", false) },
        [@"D:\Work\winspace\src"] = new[] { ("Report.cs", false) },
        [@"D:\Work\winspace\node_modules"] = new[] { ("report-lib", true) },
        [@"D:\Work\Reports"] = new[] { ("q1.pdf", false) },
        [@"D:\Clients"] = new[] { ("Game", true) },
        [@"D:\Clients\Game"] = new[] { ("Assets", true), ("ProjectSettings", true), ("Library", true) },
        [@"D:\Clients\Game\Library"] = new[] { ("report-cache", false) },
        [@"D:\Clients\Game\Assets"] = new[] { ("ReportScreen.prefab", false) },
    };

    private static IEnumerable<(string, bool)> List(string path) =>
        Disk.TryGetValue(path.TrimEnd('\\').Length == 2 ? path.TrimEnd('\\') + "\\" : path.TrimEnd('\\'), out var e) ? e : Array.Empty<(string, bool)>();

    private static FileIndex Build() => FileIndex.Build(new[] { @"D:\" }, List);

    [Fact]
    public void Finds_folders_and_files_with_full_paths()
    {
        var found = Build().Search("report");
        var paths = found.Select(f => f.Path).ToList();
        Assert.Contains(@"D:\Work\Reports", paths);
        Assert.Contains(@"D:\Work\winspace\src\Report.cs", paths);
        Assert.Contains(@"D:\Clients\Game\Assets\ReportScreen.prefab", paths);
        Assert.Equal(SearchKind.Folder, found.Single(f => f.Name == "Reports").Kind);
        Assert.All(found, f => Assert.Equal(SearchSource.Local, f.Source));
    }

    [Fact]
    public void Skips_build_output_and_package_folders()
    {
        var paths = Build().Search("report").Select(f => f.Path).ToList();
        Assert.DoesNotContain(paths, p => p.Contains("node_modules"));
        Assert.DoesNotContain(paths, p => p.Contains(@"\Library\")); // Unity's generated folder
    }

    [Fact]
    public void Folders_and_name_starts_rank_first()
    {
        var found = Build().Search("report");
        Assert.Equal("Reports", found[0].Name);
        Assert.True(found.ToList().FindIndex(f => f.Name == "Report.cs") < found.ToList().FindIndex(f => f.Name == "old-reports.zip"));
    }

    [Fact]
    public void Every_word_must_be_in_the_name()
    {
        var found = Build().Search("rep zip");
        Assert.Equal(new[] { "old-reports.zip" }, found.Select(f => f.Name));
    }

    [Fact]
    public void Ignores_case_and_too_short_queries()
    {
        Assert.NotEmpty(Build().Search("WINSPACE"));
        Assert.Empty(Build().Search("r"));
        Assert.Empty(Build().Search(""));
    }

    [Fact]
    public void Wildcards_work_in_the_index()
    {
        Assert.Equal(new[] { "q1.pdf" }, Build().Search("*.pdf").Select(f => f.Name));
        Assert.Equal(new[] { "old-reports.zip" }, Build().Search("old*.zip").Select(f => f.Name));
        Assert.Empty(Build().Search("*"));
    }

    [Fact]
    public void A_match_never_spans_two_names()
    {
        // "txt" ends one name; "\nPers" would only match across the separator.
        Assert.Empty(Build().Search("txtpers"));
    }

    [Fact]
    public void Survives_save_and_load()
    {
        var file = Path.Combine(Path.GetTempPath(), $"winspace-index-{Guid.NewGuid():N}.bin");
        try
        {
            var index = Build();
            index.Save(file);
            var loaded = FileIndex.Load(file)!;
            Assert.Equal(index.Count, loaded.Count);
            Assert.Equal(index.Search("report").Select(f => f.Path), loaded.Search("report").Select(f => f.Path));
            Assert.Equal(new[] { @"D:\" }, loaded.Roots);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Damaged_file_loads_as_nothing()
    {
        var file = Path.Combine(Path.GetTempPath(), $"winspace-index-{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(file, new byte[] { 1, 2, 3 });
        try
        {
            Assert.Null(FileIndex.Load(file));
            Assert.Null(FileIndex.Load(file + ".missing"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Roots_inside_other_roots_are_dropped()
    {
        Assert.Equal(new[] { @"E:\", @"D:\Work" }, FileIndex.Distinct(new[] { @"E:\", @"D:\Work", @"D:\Work\", @"d:\work" }));
    }

    [Theory]
    [InlineData("bin", new[] { "App.csproj", "src" }, true)]
    [InlineData("bin", new[] { "scripts" }, false)]
    [InlineData("target", new[] { "Cargo.toml" }, true)]
    [InlineData(".vscode", new string[0], false)]
    [InlineData(".config", new string[0], true)]
    [InlineData("Reports", new string[0], false)]
    public void Skip_rules(string name, string[] siblings, bool skip)
    {
        Assert.Equal(skip, FileIndex.SkipFolder(name, siblings));
    }
}
