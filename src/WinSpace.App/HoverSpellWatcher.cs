using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Threading;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// Hover spell check. When the mouse rests on a word in the field you are typing in, the word is read
/// through UI Automation (the accessibility interface screen readers use) and, if it looks misspelled,
/// a small pop-up offers fixes. Works where apps expose their text: Notepad, WordPad, Word, Outlook,
/// Edge, Chrome, most Windows apps. Apps that don't (VS Code, many Electron apps, terminals) are silently skipped.
/// </summary>
internal sealed class HoverSpellWatcher : IDisposable
{
    private const int PollMs = 100;

    private readonly Func<AppConfig> _config;
    private readonly SpellFixer _spell;
    private readonly Dispatcher _ui;
    private readonly int _ownPid = Environment.ProcessId;
    private readonly HoverTracker _tracker = new(700);
    private Thread? _thread;
    private volatile bool _running;
    private volatile bool _enabled;

    // What is shown now (written on the UI thread, read by the poller).
    private readonly object _shownGate = new();
    private Shown? _shown;
    private long _outsideSince = -1;

    private sealed record Shown(HoverPopup Popup, TextPatternRange Range, TextPattern Pattern, IntPtr Window,
        string Word, Native.RECT WordRect, Native.RECT PopupRect);

    public HoverSpellWatcher(Func<AppConfig> config, SpellFixer spell)
    {
        _config = config;
        _spell = spell;
        _ui = Dispatcher.CurrentDispatcher;
    }

    public void Configure(SpellingConfig spelling)
    {
        _tracker.DelayMs = spelling.HoverDelayMs;
        _enabled = spelling.HoverCheck;
        if (!_enabled) _ui.BeginInvoke(Hide);
        if (_enabled && _thread is null)
        {
            _running = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "WinSpace hover spell check" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
    }

    public void Dispose() => _running = false;

    private void Loop()
    {
        var clock = Stopwatch.StartNew();
        while (_running)
        {
            Thread.Sleep(PollMs);
            if (!_enabled) continue;
            try
            {
                if (!Native.GetCursorPos(out var p)) continue;
                var now = clock.ElapsedMilliseconds;
                if (KeepOrHideShown(p, now)) continue;
                if (_tracker.Update(p.X, p.Y, now)) Look(p);
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException or ArgumentException)
            {
                // The app changed or closed under us: try again on the next rest.
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                Thread.Sleep(2000);
            }
        }
    }

    /// <returns>True while a pop-up is shown and the mouse is on the word or the pop-up.</returns>
    private bool KeepOrHideShown(Native.POINT p, long now)
    {
        Shown? shown;
        lock (_shownGate) shown = _shown;
        if (shown is null) return false;

        var w = shown.WordRect;
        var r = shown.PopupRect;
        var near = HoverText.IsNear(w.Left, w.Top, w.Right, w.Bottom, p.X, p.Y, 8)
                   || HoverText.IsNear(r.Left, r.Top, r.Right, r.Bottom, p.X, p.Y, 10)
                   // the gap between the word and the pop-up
                   || HoverText.IsNear(Math.Min(w.Left, r.Left), Math.Min(w.Bottom, r.Bottom), Math.Max(w.Right, r.Right), Math.Max(w.Top, r.Top), p.X, p.Y, 4);
        if (near && GetForegroundWindow() == shown.Window)
        {
            _outsideSince = -1;
            return true;
        }
        if (_outsideSince < 0) _outsideSince = now;
        if (now - _outsideSince >= 350 || GetForegroundWindow() != shown.Window)
        {
            _outsideSince = -1;
            _ui.BeginInvoke(Hide);
            _tracker.Reset();
        }
        return true;
    }

    /// <summary>Reads the word under the mouse and shows the pop-up if it looks wrong. Runs on the poller thread.</summary>
    private void Look(Native.POINT p)
    {
        // Only the window you are working in.
        var root = GetAncestor(WindowFromPoint(p), GA_ROOT);
        if (root == IntPtr.Zero || root != GetForegroundWindow()) return;
        GetWindowThreadProcessId(root, out var pid);
        if (pid == 0 || pid == _ownPid) return;
        string name;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            name = proc.ProcessName;
        }
        catch (ArgumentException)
        {
            return;
        }
        // Excluded apps, and editors like VS Code that don't let Windows read their text (use Ctrl+Shift+Z there).
        foreach (var excluded in _config().Spelling.ExcludedApps.Concat(_config().Spelling.TextApps))
            if (string.Equals(excluded, name, StringComparison.OrdinalIgnoreCase)) return;

        var point = new System.Windows.Point(p.X, p.Y);
        var under = AutomationElement.FromPoint(point);
        if (under is null) return;

        // The text control may be the element under the mouse or one of its parents.
        TextPattern? pattern = null;
        AutomationElement? host = under;
        for (var i = 0; i < 6 && host is not null; i++)
        {
            if (host.TryGetCurrentPattern(TextPattern.Pattern, out var tp))
            {
                pattern = (TextPattern)tp;
                break;
            }
            host = TreeWalker.RawViewWalker.GetParent(host);
        }
        if (pattern is null || host is null) return;

        // Only the field you are typing in: focus must be in an editable field…
        var focused = AutomationElement.FocusedElement;
        if (focused is null || TextFocusProbe.IsEditable(focused) != true || TextFocusProbe.IsAddressBar(focused)) return;

        var range = pattern.RangeFromPoint(point);
        range.ExpandToEnclosingUnit(TextUnit.Word);
        var raw = range.GetText(64);
        var word = HoverText.CoreWord(raw, out var lead, out var trail);
        if (word is null) return;
        if (lead > 0) range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, lead);
        if (trail > 0) range.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, -trail);
        if (range.GetText(64) != word) return;

        // …the word must be inside that field (not chat history or page text next to it)…
        if (!IsInside(range.GetEnclosingElement(), focused)) return;
        // …and the text itself must be editable.
        if (TextFocusProbe.IsReadOnly(range) == true) return;

        // RangeFromPoint gives the nearest word even over empty space: make sure the mouse is really on it.
        var rects = range.GetBoundingRectangles();
        if (rects.Length == 0) return;
        var rect = rects[0];
        foreach (var more in rects) rect.Union(more);
        if (!HoverText.IsNear(rect.Left, rect.Top, rect.Right, rect.Bottom, p.X, p.Y, 3)) return;
        var wordRect = new Native.RECT
        {
            Left = (int)Math.Floor(rect.Left), Top = (int)Math.Floor(rect.Top),
            Right = (int)Math.Ceiling(rect.Right), Bottom = (int)Math.Ceiling(rect.Bottom),
        };

        // The Windows spell checker lives on the UI thread, so check there (a few milliseconds).
        _ui.BeginInvoke(() =>
        {
            var issue = _spell.CheckWord(word);
            if (issue is null) return;
            Native.GetCursorPos(out var now);
            if (!HoverText.IsNear(wordRect.Left, wordRect.Top, wordRect.Right, wordRect.Bottom, now.X, now.Y, 8)) return; // moved on
            Show(issue, range, pattern, root, wordRect);
        });
    }

    /// <summary>True when <paramref name="element"/> is <paramref name="field"/> or somewhere inside it.</summary>
    private static bool IsInside(AutomationElement? element, AutomationElement field)
    {
        var walker = TreeWalker.RawViewWalker;
        for (var i = 0; i < 12 && element is not null; i++, element = walker.GetParent(element))
            if (Automation.Compare(element, field)) return true;
        return false;
    }

    // ------------------------------------------------------------------ UI thread

    private void Show(WordIssue issue, TextPatternRange range, TextPattern pattern, IntPtr window, Native.RECT wordRect)
    {
        Hide();
        var popup = new HoverPopup(issue);
        popup.Picked += fix => _ = ReplaceAsync(fix);
        popup.AddWord += () =>
        {
            Hide();
            _spell.AddToDictionary(issue.Word);
            Toast.Show($"“{issue.Word}” added to your dictionary", new Native.POINT { X = wordRect.Left, Y = wordRect.Bottom });
        };
        popup.Dismissed += Hide;
        var popupRect = popup.ShowUnder(wordRect);
        lock (_shownGate) _shown = new Shown(popup, range, pattern, window, issue.Word, wordRect, popupRect);
    }

    private void Hide()
    {
        Shown? shown;
        lock (_shownGate)
        {
            shown = _shown;
            _shown = null;
        }
        shown?.Popup.Close();
    }

    /// <summary>Selects the hovered word in the app and pastes the fix over it.</summary>
    private async Task ReplaceAsync(string fix)
    {
        Shown? shown;
        lock (_shownGate) shown = _shown;
        if (shown is null) return;
        Hide();
        _tracker.Reset();
        var anchor = new Native.POINT { X = shown.WordRect.Left, Y = shown.WordRect.Bottom };
        var fallback = $"Couldn't change it here. Select “{shown.Word}” and press {_config().Hotkeys.FixSpelling}.";

        if (GetForegroundWindow() != shown.Window)
        {
            Toast.Show(fallback, anchor, good: false);
            return;
        }

        var guard = ClipboardGuard.Take();
        try
        {
            // 1. Ask the app to select the word (UI Automation calls go to the other app: off the UI thread).
            var uiaOk = await Task.Run(() =>
            {
                try
                {
                    if (shown.Range.GetText(64) != shown.Word) return false; // the text changed since
                    shown.Range.Select();
                    return true;
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
                {
                    return false;
                }
            });
            // Check what is really selected by copying it; Chromium apps (Claude, Slack, Chrome) don't always obey Select.
            var copied = uiaOk ? await SpellFixer.CopyAsync() : null;
            var match = SelectionMatch(copied, shown.Word);

            // 2. Otherwise double-click the word, which selects it in almost every text field.
            if (match is null && GetForegroundWindow() == shown.Window)
            {
                var w = shown.WordRect;
                KeySender.DoubleClickAt((w.Left + w.Right) / 2, (w.Top + w.Bottom) / 2);
                await Task.Delay(120);
                var copied2 = await SpellFixer.CopyAsync();
                match = SelectionMatch(copied2, shown.Word);
                if (match is null)
                    // Lengths only: your text never goes into the log.
                    Log.Info($"hover fix: couldn't select the word ({shown.Word.Length} chars) in {KeySender.ForegroundProcessName()} " +
                             $"(select gave {copied?.Length ?? 0} chars, double-click gave {copied2?.Length ?? 0})");
            }

            if (match is not { } m || GetForegroundWindow() != shown.Window)
            {
                Toast.Show(fallback, anchor, good: false);
                return;
            }

            // 3. Paste the fix over the selection, keeping any spaces the selection included.
            ClipboardGuard.SetPrivateText(m.Lead + fix + m.Trail);
            await Task.Delay(30);
            KeySender.Chord(KeySender.VK_V, KeySender.VK_CONTROL);
            await Task.Delay(250);
            Toast.Show($"{shown.Word} → {fix}", anchor);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        finally
        {
            guard.Restore();
        }
    }

    /// <summary>When the copied selection is the word with only spaces around it, the spaces to keep; otherwise null.</summary>
    private static (string Lead, string Trail)? SelectionMatch(string? copied, string word)
    {
        if (string.IsNullOrEmpty(copied)) return null;
        var core = copied.Trim();
        if (!string.Equals(core.Replace('’', '\''), word.Replace('’', '\''), StringComparison.Ordinal)) return null;
        var start = copied.IndexOf(core, StringComparison.Ordinal);
        return (copied[..start], copied[(start + core.Length)..]);
    }

    // ------------------------------------------------------------------ Win32

    private const uint GA_ROOT = 2;

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Native.POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
}
