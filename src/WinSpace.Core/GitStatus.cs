namespace WinSpace.Core;

/// <summary>What `git status --porcelain=v1 --branch` says about a project, boiled down for the panel.</summary>
public sealed record GitStatus(int Changed, int Untracked, int Ahead, int Behind, string? Branch)
{
    public static readonly GitStatus Clean = new(0, 0, 0, 0, null);

    /// <summary>Anything to commit: changed, staged, deleted or new files.</summary>
    public bool HasChanges => Changed + Untracked > 0;

    /// <summary>Worth a mark on the chip: something to commit, or commits not pushed yet.</summary>
    public bool NeedsAttention => HasChanges || Ahead > 0;

    /// <param name="isNestedRepo">
    /// Given an untracked path (relative, with '/'), whether it's a folder that is its own git repo or worktree
    /// (like .claude/worktrees/x/). Git's command line lists those as new, but git apps don't, and you can't
    /// commit them anyway: they're left out of the count.
    /// </param>
    public static GitStatus Parse(string output, Func<string, bool>? isNestedRepo = null)
    {
        int changed = 0, untracked = 0, ahead = 0, behind = 0;
        string? branch = null;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length < 2) continue;
            if (line.StartsWith("## "))
            {
                (branch, ahead, behind) = ParseBranch(line[3..]);
                continue;
            }
            if (line.StartsWith("??"))
            {
                var path = line[3..].Trim().Trim('"');
                if (path.EndsWith('/') && isNestedRepo?.Invoke(path) == true) continue;
                untracked++;
            }
            else if (line.StartsWith("!!")) continue; // ignored files, only shown when asked for
            else changed++;
        }
        return new GitStatus(changed, untracked, ahead, behind, branch);
    }

    // "main...origin/main [ahead 2, behind 1]", "main", "No commits yet on main", "HEAD (no branch)"
    private static (string? Branch, int Ahead, int Behind) ParseBranch(string s)
    {
        int ahead = 0, behind = 0;
        var bracket = s.IndexOf(" [", StringComparison.Ordinal);
        if (bracket >= 0)
        {
            var inside = s[(bracket + 2)..].TrimEnd(']');
            foreach (var part in inside.Split(','))
            {
                var p = part.Trim();
                if (p.StartsWith("ahead ") && int.TryParse(p[6..], out var a)) ahead = a;
                else if (p.StartsWith("behind ") && int.TryParse(p[7..], out var b)) behind = b;
            }
            s = s[..bracket];
        }
        const string noCommits = "No commits yet on ";
        if (s.StartsWith(noCommits)) s = s[noCommits.Length..];
        var dots = s.IndexOf("...", StringComparison.Ordinal);
        var branch = dots >= 0 ? s[..dots] : s;
        return (branch.Length == 0 ? null : branch, ahead, behind);
    }

    /// <summary>Hover text for the chip's mark.</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (Changed > 0) parts.Add(Changed == 1 ? "1 changed file" : $"{Changed} changed files");
        if (Untracked > 0) parts.Add(Untracked == 1 ? "1 new file" : $"{Untracked} new files");
        if (Ahead > 0) parts.Add(Ahead == 1 ? "1 commit not pushed" : $"{Ahead} commits not pushed");
        if (Behind > 0) parts.Add(Behind == 1 ? "1 commit to pull" : $"{Behind} commits to pull");
        var what = parts.Count == 0 ? "Nothing to commit" : string.Join(", ", parts);
        return Branch is null ? what : $"{Branch}: {what}";
    }

    /// <summary>Whether a folder is the top of a git repository (.git folder, or a .git file for worktrees and submodules).</summary>
    public static bool IsRepo(string folder, Func<string, bool> dirExists, Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        var git = Path.Combine(folder, ".git");
        return dirExists(git) || fileExists(git);
    }
}
