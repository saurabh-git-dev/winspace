using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace WinSpace;

/// <summary>Asks Windows' accessibility interface whether keyboard focus is in a field you can type in.</summary>
internal static class TextFocusProbe
{
    /// <returns>true / false, or null when the app doesn't answer within <paramref name="timeoutMs"/>.</returns>
    public static async Task<bool?> IsEditableFocusAsync(int timeoutMs = 300)
    {
        // The question goes to the other app: keep it off the UI thread and don't wait forever.
        var probe = Task.Run(() =>
        {
            try
            {
                var f = AutomationElement.FocusedElement;
                return f is null ? null : IsEditable(f);
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
            {
                return (bool?)null;
            }
        });
        var done = await Task.WhenAny(probe, Task.Delay(timeoutMs));
        return done == probe ? probe.Result : null;
    }

    /// <summary>
    /// true when you can type into the element, false when you can't (buttons, web page text, read-only boxes,
    /// password fields), null when the app doesn't say.
    /// </summary>
    public static bool? IsEditable(AutomationElement f)
    {
        var current = f.Current;
        if (current.ProcessId == Environment.ProcessId) return false;
        if (current.IsPassword) return false; // never copy from or paste into password fields
        // Nor into other secret boxes: card numbers, CVV, PIN, one-time codes, SSN, keys.
        if (WinSpace.Core.SensitiveField.Is(current.Name, current.AutomationId, current.HelpText)) return false;

        if (f.TryGetCurrentPattern(ValuePattern.Pattern, out var vp) && ((ValuePattern)vp).Current.IsReadOnly) return false;

        // Browsers report web page text as a "document" too; the read-only attribute tells it apart from an editor.
        if (f.TryGetCurrentPattern(TextPattern.Pattern, out var tp))
        {
            var pattern = (TextPattern)tp;
            var probe = pattern.GetSelection() is { Length: > 0 } sel ? sel[0] : null;
            if (probe is not null && IsReadOnly(probe) == true) return false;
        }

        var type = current.ControlType;
        if (type == ControlType.Edit) return true;
        if (type == ControlType.Document) return tp is not null && current.IsKeyboardFocusable;
        // Generic containers some apps use for their editors: an editable value is a good sign.
        if (type == ControlType.Pane || type == ControlType.Custom || type == ControlType.Group) return vp is not null ? true : null;
        // Everything else is not a text box, even with an editable value:
        // Explorer's file rows (renamable names), tree items, sliders, spinners, cells.
        return false;
    }

    /// <summary>A browser's address bar (no badge or hover spell check there).</summary>
    public static bool IsAddressBar(AutomationElement f)
    {
        try
        {
            var c = f.Current;
            return WinSpace.Core.AddressBar.Is(c.ClassName, c.AutomationId, c.Name);
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>true / false from the text's read-only attribute; null when the app doesn't report it.</summary>
    public static bool? IsReadOnly(TextPatternRange range)
    {
        var value = range.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
        if (value is bool b) return b;
        if (value == TextPattern.MixedAttributeValue) return true; // partly read-only: treat as not editable
        return null;
    }
}
