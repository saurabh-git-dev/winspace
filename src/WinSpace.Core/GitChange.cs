namespace WinSpace.Core;

/// <summary>Which file changes in a repo can change its git status (so they're worth a fresh check).</summary>
public static class GitChange
{
    /// <summary>Inside .git, only these move the status: staging, commits, branch switches, pulls and pushes.</summary>
    private static readonly string[] GitFiles = { "index", "HEAD", "packed-refs", "FETCH_HEAD", "ORIG_HEAD", "MERGE_HEAD" };

    public static bool Matters(string repo, string path)
    {
        var root = repo.TrimEnd('\\') + "\\";
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
        var rel = path.Substring(root.Length);
        if (rel.Equals(".git", StringComparison.OrdinalIgnoreCase)) return true;
        if (rel.StartsWith(@".git\", StringComparison.OrdinalIgnoreCase))
        {
            var inGit = rel.Substring(5);
            if (inGit.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)) return false; // the real file follows
            return inGit.StartsWith(@"refs\", StringComparison.OrdinalIgnoreCase)
                   || GitFiles.Contains(inGit, StringComparer.OrdinalIgnoreCase);
        }
        // Your own files: anything but build output and package folders (usually git-ignored, and very busy).
        // Judged inside the repo only: a repo that itself lives under such a folder must still refresh.
        return !SearchFilters.IsNoise("\\" + rel);
    }
}
