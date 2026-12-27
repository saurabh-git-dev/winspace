using System.Text;

namespace WinSpace.Core;

/// <summary>
/// Sound-alike matching for search, the last fallback after exact text and typos: "fone" finds "Phone",
/// "kubernets" finds "Kubernetes". Each word becomes a rough English sound key (ph→f, ck→k, soft c→s,
/// sh/ch→x, th→0, vowels dropped after the first letter, double letters once), and the keys are compared.
/// </summary>
public static class Phonetic
{
    public const int MinLength = 3;

    /// <summary>The sound key of one word.</summary>
    public static string Key(ReadOnlySpan<char> word)
    {
        var s = new StringBuilder(word.Length);
        foreach (var ch in word)
            if (char.IsLetterOrDigit(ch)) s.Append(char.ToLowerInvariant(ch));
        var w = s.ToString();
        if (w.Length == 0) return "";
        // Silent or merged letters at the start.
        if (w.StartsWith("kn") || w.StartsWith("gn") || w.StartsWith("pn") || w.StartsWith("wr")) w = w[1..];
        else if (w.StartsWith("wh")) w = "w" + w[2..];
        else if (w.StartsWith('x')) w = "s" + w[1..];

        var key = new StringBuilder(w.Length);
        for (var i = 0; i < w.Length; i++)
        {
            var c = w[i];
            var next = i + 1 < w.Length ? w[i + 1] : '\0';
            string sound;
            switch (c)
            {
                case 'p' when next == 'h': sound = "f"; i++; break;
                case 'c' when next == 'k': sound = "k"; i++; break;
                case 'c' when next == 'h': sound = "x"; i++; break;
                case 's' when next == 'h': sound = "x"; i++; break;
                case 't' when next == 'h': sound = "0"; i++; break;
                case 'g' when next == 'h': sound = i == 0 ? "g" : ""; i++; break; // ghost, but night
                case 'c' when next is 'e' or 'i' or 'y': sound = "s"; break;
                case 'c' or 'q': sound = "k"; break;
                case 'x': sound = "ks"; break;
                case 'z': sound = "s"; break;
                case 'd' when next == 'g': sound = "j"; i++; break;
                case 'h' or 'w' when i > 0: sound = ""; break; // mostly silent inside words
                case 'a' or 'e' or 'i' or 'o' or 'u' or 'y': sound = i == 0 ? "a" : ""; break;
                default: sound = c.ToString(); break;
            }
            foreach (var k in sound)
                if (key.Length == 0 || key[^1] != k) key.Append(k);
        }
        return key.ToString();
    }

    /// <summary>Whether <paramref name="typed"/> sounds like some word in <paramref name="text"/> (or how it starts, for keys of four or more).</summary>
    public static bool Near(ReadOnlySpan<char> text, string typed)
    {
        if (typed.Length < MinLength) return false;
        var want = Key(typed);
        if (want.Length < 2) return false;
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var boundary = i == text.Length || !char.IsLetterOrDigit(text[i]) || (i > 0 && char.IsUpper(text[i]) && char.IsLower(text[i - 1]));
            if (boundary && start >= 0)
            {
                var have = Key(text[start..i]);
                // The whole word, or how a word starts once the key is long enough to mean something.
                if ((have == want || (want.Length >= 4 && have.StartsWith(want, StringComparison.Ordinal))) && Spelled(text[start..i], typed))
                    return true;
                start = -1;
            }
            if (i < text.Length && char.IsLetterOrDigit(text[i]) && start < 0) start = i;
        }
        return false;
    }

    /// <summary>
    /// Sound keys are rough ("zzqqx" and "success" share one), so the spelling must be near too:
    /// at most half the typed letters different from how the word starts.
    /// </summary>
    private static bool Spelled(ReadOnlySpan<char> word, string typed)
    {
        var max = typed.Length / 2;
        for (var len = typed.Length - 1; len <= typed.Length + 2; len++)
            if (len >= 1 && len <= word.Length && Typo.Distance(word[..len], typed, max) <= max) return true;
        return false;
    }
}
