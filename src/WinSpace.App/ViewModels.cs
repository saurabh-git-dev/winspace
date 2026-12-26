using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace WinSpace;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

/// <summary>One clickable thing: a project, folder, app or tool.</summary>
public sealed class TileViewModel : Observable
{
    private static readonly Brush RunningBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x84)));
    private static readonly Brush IdleBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush MissingBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x9C, 0x6B)));

    private bool _isRunning;

    public TileViewModel(string name, string glyph, Action invoke)
    {
        Name = name;
        Glyph = glyph;
        Invoke = invoke;
        InvokeInFront = invoke;
    }

    public string Name { get; }
    public string Glyph { get; }
    public Action Invoke { get; }

    /// <summary>What opening it from search does: like <see cref="Invoke"/>, but apps always come to the front.</summary>
    public Action InvokeInFront { get; init; }
    private ImageSource? _icon;

    /// <summary>Real icon; search results get theirs filled in just after they appear.</summary>
    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (Set(ref _icon, value)) Raise(nameof(ShowGlyph));
        }
    }

    /// <summary>The search result this tile stands for (search menu only).</summary>
    public WinSpace.Core.SearchItem? Search { get; init; }
    public string? ProcessName { get; init; }
    public string? Detail { get; init; }
    /// <summary>The expanded path or address, shown under the name in the quick bar menus.</summary>
    public string Path { get; init; } = "";
    /// <summary>The item's group name, shown at the right of its row in the quick bar menu.</summary>
    public string? Group { get; init; }
    /// <summary>The heading it sits under in the quick bar menu: "Projects" or "Folders".</summary>
    public string Section { get; init; } = "";
    public bool IsMissing { get; init; }
    /// <summary>A code project: its chip gets a folder button that opens it in Explorer.</summary>
    public bool IsProject => Section == "Projects";
    public Brush GlyphBrush { get; init; } = Freeze(new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xEC)));

    public bool ShowGlyph => Icon is null;
    public bool IsApp => ProcessName is not null;
    public string Tooltip => Detail is null ? Name : $"{Name}\n{Detail}";
    public double Opacity => IsMissing ? 0.55 : 1.0;

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (Set(ref _isRunning, value))
            {
                Raise(nameof(StatusText));
                Raise(nameof(StatusBrush));
            }
        }
    }

    private WinSpace.Core.GitStatus? _git;

    /// <summary>Git state of a code project (null: not a repo or not checked yet). Set by the background checker.</summary>
    public WinSpace.Core.GitStatus? Git
    {
        get => _git;
        set
        {
            if (Set(ref _git, value))
            {
                Raise(nameof(GitNeedsAttention));
                Raise(nameof(GitText));
                Raise(nameof(GitTooltip));
                Raise(nameof(IsGitRepo));
                Raise(nameof(GitBranch));
                Raise(nameof(HasGitText));
            }
        }
    }

    public bool GitNeedsAttention => _git?.NeedsAttention == true;
    /// <summary>Short count on the mark: files to commit, or ↑n when only commits are left to push.</summary>
    public string GitText => _git is null || !_git.NeedsAttention ? "" : _git.HasChanges ? (_git.Changed + _git.Untracked).ToString() : $"↑{_git.Ahead}";

    /// <summary>A git repo: the git mark always shows, with the branch; the count only when there's something to do.</summary>
    public bool IsGitRepo => _git is not null;
    public string GitBranch => _git is null ? "" : _git.Branch ?? "detached";
    public bool HasGitText => GitText.Length > 0;
    public string GitTooltip => _git is null ? "" : "Git · " + _git.Describe();

    // ---- the star on search results (folders and projects): not saved → folder → code project → not saved

    private WinSpace.Core.FavoriteState? _favorite;

    /// <summary>Null hides the star (apps, files, the saved list itself).</summary>
    public WinSpace.Core.FavoriteState? Favorite
    {
        get => _favorite;
        set
        {
            if (Set(ref _favorite, value))
            {
                Raise(nameof(HasStar));
                Raise(nameof(StarGlyph));
                Raise(nameof(StarBrush));
                Raise(nameof(StarTooltip));
            }
        }
    }

    public bool HasStar => _favorite is not null;
    public string StarGlyph => _favorite is WinSpace.Core.FavoriteState.None or null ? "\uE734" : "\uE735";
    public Brush StarBrush => _favorite switch
    {
        WinSpace.Core.FavoriteState.Folder or WinSpace.Core.FavoriteState.App => FolderStarBrush,
        WinSpace.Core.FavoriteState.Project => ProjectStarBrush,
        _ => IdleBrush,
    };
    public string StarTooltip => _favorite switch
    {
        WinSpace.Core.FavoriteState.Folder => "Saved as a folder · click to make it a code project",
        WinSpace.Core.FavoriteState.Project => "Saved as a code project · click to remove",
        WinSpace.Core.FavoriteState.App => "Saved to your apps · click to remove",
        _ when Search?.Kind == WinSpace.Core.SearchKind.App => "Save to your apps",
        _ => "Save to your folders",
    };

    private static readonly Brush FolderStarBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xD3, 0x5C)));
    private static readonly Brush ProjectStarBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x4C, 0xC2, 0xFF)));

    /// <summary>What a click on the star does (set by the controller).</summary>
    public Action? ToggleFavorite { get; init; }

    public string StatusText => IsMissing ? "not found" : !IsApp ? "" : IsRunning ? "running" : "start";
    public Brush StatusBrush => IsMissing ? MissingBrush : IsRunning ? RunningBrush : IdleBrush;

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }
}

/// <summary>A named row of icon-only tiles, such as Terminals.</summary>
public sealed class TileGroupViewModel
{
    public TileGroupViewModel(string name) => Name = name;
    public string Name { get; }
    public System.Collections.ObjectModel.ObservableCollection<TileViewModel> Tiles { get; } = new();
}

public sealed class ClockViewModel : Observable
{
    private string _time = "";
    private string _day = "";
    private string _offset = "";

    public ClockViewModel(string label, TimeZoneInfo zone)
    {
        Label = label;
        Zone = zone;
    }

    public string Label { get; }
    public TimeZoneInfo Zone { get; }
    public string Time { get => _time; set => Set(ref _time, value); }
    public string Day { get => _day; set { if (Set(ref _day, value)) Raise(nameof(Subtitle)); } }
    public string Offset { get => _offset; set { if (Set(ref _offset, value)) Raise(nameof(Subtitle)); } }

    private string _zone = "";
    private string _zoneName = "";

    /// <summary>Short zone in the card's top-right corner ("UTC+5:30").</summary>
    public string ZoneShort { get => _zone; set => Set(ref _zone, value); }
    public string ZoneName { get => _zoneName; set { if (Set(ref _zoneName, value)) { Raise(nameof(Subtitle)); Raise(nameof(Tooltip)); } } }

    /// <summary>Hover text: the zone's full name, and the day and difference from you when they apply.</summary>
    public string Tooltip => Subtitle == ZoneName ? ZoneName : $"{ZoneName} · {Subtitle}";

    /// <summary>Day (if not today) and difference from you; on your own clock, your zone's name.</summary>
    public string Subtitle
    {
        get
        {
            var parts = new[] { Day, Offset }.Where(s => !string.IsNullOrEmpty(s)).ToList();
            return parts.Count > 0 ? string.Join(" · ", parts) : ZoneName;
        }
    }
}

/// <summary>A row in the panel's recent list: a screenshot or a recording.</summary>
public sealed class MediaViewModel
{
    public MediaViewModel(string path, bool isVideo, ImageSource? thumbnail, string title, string label, System.DateTime stamp)
    {
        Path = path;
        IsVideo = isVideo;
        Thumbnail = thumbnail;
        Title = title;
        Label = label;
        Stamp = stamp;
    }

    public string Path { get; }
    public bool IsVideo { get; }
    public ImageSource? Thumbnail { get; }
    public bool HasThumbnail => Thumbnail is not null;
    public string Title { get; }
    public string Label { get; }
    /// <summary>When the file was last written, to notice edits.</summary>
    public System.DateTime Stamp { get; }
    public string OpenGlyph => IsVideo ? "\uE768" : "\uE70F";
    public string OpenTooltip => IsVideo ? "Play" : "Edit: crop, draw, box, arrow, highlight";
    public string CopyTooltip => IsVideo ? "Copy the video file (paste into chat or a folder)" : "Copy to clipboard";
}
