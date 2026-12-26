using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class RecentMediaTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
    private static MediaFile F(string name, int minutesAgo, bool video = false) => new(name, Now.AddMinutes(-minutesAgo), video);
    private static readonly HashSet<string> None = new();

    [Fact]
    public void Newest_first_and_only_from_the_last_15_minutes()
    {
        var files = new[] { F("a.png", 10), F("b.mp4", 2, video: true), F("old.png", 20), F("c.png", 5) };
        var list = RecentMedia.Visible(files, Now, None);
        Assert.Equal(new[] { "b.mp4", "c.png", "a.png" }, list.Select(f => f.Path));
        Assert.True(list[0].IsVideo);
    }

    [Fact]
    public void At_most_five()
    {
        var files = Enumerable.Range(1, 7).Select(i => F($"{i}.png", i)).ToList();
        Assert.Equal(new[] { "1.png", "2.png", "3.png", "4.png", "5.png" }, RecentMedia.Visible(files, Now, None).Select(f => f.Path));
    }

    [Fact]
    public void Closing_one_does_not_bring_an_older_one_back()
    {
        var files = Enumerable.Range(1, 7).Select(i => F($"{i}.png", i)).ToList();
        var closed = new HashSet<string> { "2.png" };
        Assert.Equal(new[] { "1.png", "3.png", "4.png", "5.png" }, RecentMedia.Visible(files, Now, closed).Select(f => f.Path));
    }

    [Fact]
    public void A_new_file_pushes_the_oldest_out()
    {
        var files = Enumerable.Range(1, 5).Select(i => F($"{i}.png", i)).Append(F("new.mp4", 0, true)).ToList();
        var list = RecentMedia.Visible(files, Now, None);
        Assert.Equal("new.mp4", list[0].Path);
        Assert.DoesNotContain(list, f => f.Path == "5.png");
    }

    [Fact]
    public void Day_labels()
    {
        var today = new DateTime(2026, 12, 26);
        Assert.Equal("Today 18:40", RecentMedia.When(new DateTime(2026, 12, 26, 18, 40, 0), today));
        Assert.Equal("Yesterday 09:05", RecentMedia.When(new DateTime(2026, 12, 25, 9, 5, 0), today));
        Assert.Equal("Mon 21 Dec 14:00", RecentMedia.When(new DateTime(2026, 12, 21, 14, 0, 0), today));
    }
}
