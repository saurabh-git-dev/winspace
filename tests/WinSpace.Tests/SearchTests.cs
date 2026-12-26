using System;
using System.IO;
using System.Linq;
using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class SearchTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    private static SearchItem App(string name) => new(SearchKind.App, name, $@"C:\Apps\{name}.lnk", SearchSource.Apps) { Target = $@"C:\Apps\{name}.lnk" };
    private static SearchItem Folder(string name, SearchSource source = SearchSource.Index) => new(SearchKind.Folder, name, $@"E:\{name}", source);
    private static SearchItem File(string name) => new(SearchKind.File, name, $@"E:\docs\{name}", SearchSource.Index);
    private static SearchItem Project(string name) => new(SearchKind.Project, name, $@"E:\code\{name}", SearchSource.Saved);

    // ---------------------------------------------------------------- history

    [Fact]
    public void Picks_fade_by_half_every_two_weeks()
    {
        var h = new SearchHistory();
        h.Record("a", null, Now);
        Assert.Equal(1, h.Frecency("a", Now), 3);
        Assert.Equal(0.5, h.Frecency("a", Now.AddDays(14)), 3);
        Assert.Equal(0, h.Frecency("never", Now));
    }

    [Fact]
    public void Repeat_picks_add_up()
    {
        var h = new SearchHistory();
        h.Record("a", "x", Now);
        h.Record("a", "x", Now);
        Assert.Equal(2, h.Frecency("a", Now), 3);
    }

    [Fact]
    public void Typed_text_matches_by_prefix_either_way()
    {
        var h = new SearchHistory();
        h.Record("acme", "acm", Now);
        Assert.Equal(1, h.QueryHits("acme", "ac"));   // you've typed less this time
        Assert.Equal(1, h.QueryHits("acme", "acme")); // or more
        Assert.Equal(1, h.QueryHits("acme", "ACM"));  // case doesn't matter
        Assert.Equal(0, h.QueryHits("acme", "x"));
        Assert.Equal(0, h.QueryHits("acme", ""));
    }

    [Fact]
    public void History_stays_small()
    {
        var h = new SearchHistory();
        for (var i = 0; i < SearchHistory.MaxEntries + 50; i++) h.Record($"k{i}", null, Now.AddMinutes(i));
        Assert.True(h.Entries.Count <= SearchHistory.MaxEntries);
        Assert.True(h.Entries.ContainsKey($"k{SearchHistory.MaxEntries + 49}")); // the newest stays
    }

    [Fact]
    public void History_saves_and_loads()
    {
        var file = Path.Combine(Path.GetTempPath(), $"ws-history-{Guid.NewGuid():N}.json");
        try
        {
            var h = new SearchHistory();
            h.Record("a", "abc", Now);
            h.Save(file);
            var back = SearchHistory.Load(file);
            Assert.Equal(1, back.QueryHits("a", "ab"));
            Assert.Equal(1, back.Frecency("a", Now), 3);
        }
        finally
        {
            System.IO.File.Delete(file);
        }
    }

    [Fact]
    public void Damaged_history_file_starts_fresh()
    {
        var file = Path.Combine(Path.GetTempPath(), $"ws-history-{Guid.NewGuid():N}.json");
        try
        {
            System.IO.File.WriteAllText(file, "{ not json");
            Assert.Empty(SearchHistory.Load(file).Entries);
        }
        finally
        {
            System.IO.File.Delete(file);
        }
    }

    // ---------------------------------------------------------------- ranking

    [Fact]
    public void Better_match_wins_with_no_history()
    {
        var ranked = SearchRanker.Rank(new[] { File("my-notes.txt"), App("Notepad") }, "note", new SearchHistory(), Now);
        Assert.Equal("Notepad", ranked[0].Item.Name);
    }

    [Fact]
    public void What_you_picked_after_typing_this_comes_first()
    {
        var h = new SearchHistory();
        var portal = Folder("Portal");
        h.Record(portal.Key, "po", Now);
        h.Record(portal.Key, "po", Now);
        var ranked = SearchRanker.Rank(new[] { App("PowerShell"), portal }, "po", h, Now);
        Assert.Equal("Portal", ranked[0].Item.Name);
    }

    [Fact]
    public void Things_you_open_often_rise()
    {
        var h = new SearchHistory();
        var b = File("report-b.docx");
        for (var i = 0; i < 4; i++) h.Record(b.Key, null, Now);
        var ranked = SearchRanker.Rank(new[] { File("report-a.docx"), b }, "report", h, Now);
        Assert.Equal("report-b.docx", ranked[0].Item.Name);
    }

    [Fact]
    public void Type_order_breaks_ties()
    {
        var ranked = SearchRanker.Rank(new[] { File("Slack"), Folder("Slack"), App("Slack") }, "slack", new SearchHistory(), Now);
        Assert.Equal(new[] { SearchKind.App, SearchKind.Folder, SearchKind.File }, ranked.Select(r => r.Item.Kind));
    }

    [Fact]
    public void Saved_items_beat_lookalike_index_results()
    {
        var saved = Folder("Downloads", SearchSource.Saved) with { Path = @"C:\Users\me\Downloads" };
        var other = Folder("Downloads") with { Path = @"D:\old\Downloads" };
        var ranked = SearchRanker.Rank(new[] { other, saved }, "down", new SearchHistory(), Now);
        Assert.Equal(SearchSource.Saved, ranked[0].Item.Source);
    }

    [Fact]
    public void Same_thing_from_two_sources_shows_once()
    {
        var saved = Folder("Portal", SearchSource.Saved);
        var indexed = Folder("Portal");
        var ranked = SearchRanker.Rank(new[] { indexed, saved }, "portal", new SearchHistory(), Now);
        Assert.Single(ranked);
        Assert.Equal(SearchSource.Saved, ranked[0].Item.Source);
    }

    [Fact]
    public void Files_and_apps_match_on_name_only()
    {
        var file = new SearchItem(SearchKind.File, "readme.md", @"E:\portal\readme.md", SearchSource.Index);
        Assert.Empty(SearchRanker.Rank(new[] { file }, "portal", new SearchHistory(), Now));
        Assert.Single(SearchRanker.Rank(new[] { Project("Portal") with { Path = @"D:\Clients\x" } }, "clients", new SearchHistory(), Now));
    }

    [Fact]
    public void Scattered_letters_only_count_for_saved_items()
    {
        var apps = new[] { App("Firefox Private Browsing"), App("Report a Problem") };
        var ranked = SearchRanker.Rank(apps, "rep", new SearchHistory(), Now);
        Assert.Equal(new[] { "Report a Problem" }, ranked.Select(r => r.Item.Name));

        // Your own saved items still match loosely.
        Assert.Single(SearchRanker.Rank(new[] { Project("winspace") }, "wnsp", new SearchHistory(), Now));
    }

    [Fact]
    public void Saved_paths_match_as_text_not_scattered_letters()
    {
        var desktop = Folder("Desktop", SearchSource.Saved) with { Path = @"C:\Users\you\Desktop" };
        Assert.Empty(SearchRanker.Rank(new[] { desktop }, "rep", new SearchHistory(), Now));
        Assert.Single(SearchRanker.Rank(new[] { desktop }, "users", new SearchHistory(), Now));
    }

    [Fact]
    public void Shallow_files_rank_above_deeply_buried_ones()
    {
        var deep = new SearchItem(SearchKind.File, "report.txt", @"C:\Users\me\Downloads\x\build\a\b\c\d\report.txt", SearchSource.Index);
        var near = new SearchItem(SearchKind.File, "report.pdf", @"C:\Users\me\Documents\report.pdf", SearchSource.Index);
        var ranked = SearchRanker.Rank(new[] { deep, near }, "report", new SearchHistory(), Now);
        Assert.Equal("report.pdf", ranked[0].Item.Name);
    }

    [Fact]
    public void Non_matches_are_dropped()
    {
        Assert.Empty(SearchRanker.Rank(new[] { App("Slack") }, "zzz", new SearchHistory(), Now));
    }

    // ---------------------------------------------------------------- layout

    [Fact]
    public void Layout_puts_best_match_first_then_kinds_in_order()
    {
        var ranked = SearchRanker.Rank(new[] { File("acme-notes.txt"), Project("ACME"), App("ACME tool"), Folder("acme-old") }, "acme", new SearchHistory(), Now);
        var rows = SearchLayout.Arrange(ranked);
        Assert.Equal(SearchLayout.BestMatch, rows[0].Section);
        var sections = rows.Skip(1).Select(r => r.Section).Distinct().ToList();
        var order = new[] { "Apps", "Projects", "Folders", "Files" };
        Assert.Equal(order.Where(sections.Contains), sections);
        Assert.Equal(rows.Count, rows.Select(r => r.Result.Item.Key).Distinct().Count()); // nothing twice
    }

    [Fact]
    public void Layout_caps_each_kind()
    {
        var files = Enumerable.Range(0, 30).Select(i => File($"note{i}.txt"));
        var rows = SearchLayout.Arrange(SearchRanker.Rank(files, "note", new SearchHistory(), Now));
        Assert.Equal(1 + SearchLayout.LimitOf(SearchKind.File), rows.Count);
    }

    // ---------------------------------------------------------------- staged results

    [Fact]
    public void Fast_results_show_before_slow_ones_arrive()
    {
        var s = new SearchSession();
        var gen = s.Start("po", new[] { SearchSource.Index });
        s.Add(gen, SearchSource.Apps, new[] { App("PowerShell") });
        Assert.Single(s.All);
        Assert.Contains(SearchSource.Index, s.Pending);

        s.Add(gen, SearchSource.Index, new[] { File("poem.txt") });
        Assert.Equal(2, s.All.Count());
        Assert.Empty(s.Pending);
    }

    [Fact]
    public void Late_results_from_an_older_query_are_dropped()
    {
        var s = new SearchSession();
        var old = s.Start("p", new[] { SearchSource.Index });
        var now = s.Start("po", new[] { SearchSource.Index });
        Assert.False(s.Add(old, SearchSource.Index, new[] { File("p.txt") }));
        Assert.Empty(s.All);
        Assert.True(s.Add(now, SearchSource.Index, new[] { File("po.txt") }));
        Assert.Single(s.All);
    }
}
