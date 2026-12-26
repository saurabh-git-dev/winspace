using System.Text.RegularExpressions;

namespace WinSpace.Core;

/// <summary>
/// Fields where spelling help must never look: passwords (also caught by Windows' own password flag),
/// and boxes that aren't flagged but still hold secrets — card numbers, CVV, PIN, one-time codes, SSN, keys.
/// Recognised by the field's name and id as the app reports them to Windows.
/// </summary>
public static class SensitiveField
{
    private static readonly Regex Words = new(
        @"pass ?(word|code|phrase)|\bpwd\b|\bpin\b|\botp\b|one[- ]?time|verification code|security code|auth(entication)? code|" +
        @"\b2fa\b|\bmfa\b|\bcvv2?\b|\bcvc\b|\bcsc\b|card ?number|credit ?card|\bcc[-_ ]?(num|number)\b|expir(y|ation)|" +
        @"\biban\b|routing|account ?number|\bssn\b|social security|tax ?id|national id|passport|" +
        @"secret|api ?key|access ?key|private ?key|\btoken\b|recovery (code|phrase|key)|seed phrase",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool Is(string? name, string? automationId, string? helpText = null)
    {
        foreach (var s in new[] { name, automationId, helpText })
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            // "cardNumber", "card_number", "card-number" all read as "card number".
            var spaced = Regex.Replace(s, "([a-z])([A-Z])", "$1 $2").Replace('_', ' ').Replace('-', ' ');
            if (Words.IsMatch(spaced) || Words.IsMatch(s)) return true;
        }
        return false;
    }
}
