using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Threading;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// Follows the text box that has keyboard focus (through UI Automation, the interface screen readers use),
/// keeps a <see cref="FieldBadge"/> on it, rechecks the text about a second after you stop typing,
/// and on click opens the review card for the whole box and pastes the fixed text back.
/// </summary>
internal sealed class FieldBadgeWatcher : IDisposable
{
    private const int PollMs = 250;
    private const int QuietMs = 900;

    private readonly Func<AppConfig> _config;
    private readonly SpellFixer _spell;
    private readonly Action<string, BadgeOffset> _saveOffset;
    private readonly Dispatcher _ui;
    private readonly int _ownPid = Environment.ProcessId;
    private FieldBadge? _badge; // UI thread only
    private Thread? _thread;
    private volatile bool _running, _enabled, _checking, _reviewOpen;

    // The box being watched (poll thread), and what the UI needs (under _gate).
    private readonly object _gate = new();
    private AutomationElement? _field;
    private int[]? _fieldId;
    private IntPtr _window;
    private string _app = "";
    private string? _text;
    private long _changedAt;
    private string? _checkedText;
    private (BadgeTone Tone, int Count) _state = (BadgeTone.Checking, 0);
    private System.Windows.Rect _rect;

    public FieldBadgeWatcher(Func<AppConfig> config, SpellFixer spell, Action<string, BadgeOffset> saveOffset)
    {
        _config = config;
        _spell = spell;
        _saveOffset = saveOffset;
        _ui = Dispatcher.CurrentDispatcher;
    }

    public void Configure(SpellingConfig spelling)
    {
        _enabled = spelling.BadgeOn;
        if (!_enabled) _ui.BeginInvoke(HideBadge);
        if (_enabled && _thread is null)
        {
            _running = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "WinSpace text-box badge" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
    }

    public void Dispose()
    {
        _running = false;
        _ui.BeginInvoke(() => _badge?.Close());
    }

    // ------------------------------------------------------------------ poll thread

    private void Loop()
    {
        var clock = Stopwatch.StartNew();
        while (_running)
        {
            Thread.Sleep(PollMs);
            if (_reviewOpen) continue;
            if (!_enabled)
            {
                Forget();
                continue;
            }
            try
            {
                Poll(clock.ElapsedMilliseconds);
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException or ArgumentException)
            {
                Forget(); // the box went away
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                Forget();
                Thread.Sleep(2000);
            }
        }
    }

    private void Poll(long now)
    {
        var window = GetForegroundWindow();
        GetWindowThreadProcessId(window, out var pid);
        if (pid == 0 || pid == _ownPid)
        {
            Forget(); // WinSpace's own windows (quick bar, panel)
            return;
        }

        var focused = AutomationElement.FocusedElement;
        if (focused is null)
        {
            Forget();
            return;
        }

        var id = focused.GetRuntimeId();
        if (_fieldId is null || !id.SequenceEqual(_fieldId))
        {
            // A different element has focus: is it a box you type in, in an app the badge may watch?
            if (TextFocusProbe.IsEditable(focused) != true || TextFocusProbe.IsAddressBar(focused))
            {
                Forget();
                return;
            }
            string app;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                app = p.ProcessName;
            }
            catch (ArgumentException)
            {
                return;
            }
            // Excluded apps, and editors like VS Code whose text Windows can't read: the badge would show a false ✓.
            var spelling = _config().Spelling;
            if (spelling.ExcludedApps.Concat(spelling.TextApps).Any(a => string.Equals(a, app, StringComparison.OrdinalIgnoreCase)))
            {
                Forget();
                return;
            }
            lock (_gate)
            {
                _field = focused;
                _fieldId = id;
                _window = window;
                _app = app;
                _text = null;
                _checkedText = null;
                _state = (BadgeTone.Checking, 0);
            }
        }

        var field = _field!;
        var rect = field.Current.BoundingRectangle;
        if (rect.IsEmpty || rect.Width < 60 || rect.Height < 14)
        {
            HideOnUi();
            return;
        }

        var text = ReadText(field);
        if (!Badge.HasWords(text))
        {
            lock (_gate)
            {
                // Emptied (a message sent, text cleared): forget the old result, so the next text
                // starts from "checking" instead of showing the previous count.
                _text = text;
                _checkedText = null;
                _state = (BadgeTone.Checking, 0);
            }
            HideOnUi(); // an empty box gets no badge
            return;
        }

        (BadgeTone, int) state;
        lock (_gate)
        {
            if (text != _text)
            {
                _text = text;
                _changedAt = now;
            }
            _rect = rect;
            if (text!.Length > Badge.MaxChars) _state = (BadgeTone.TooLong, 0);
            else if (text != _checkedText && !_checking && now - _changedAt >= QuietMs) StartCheck(text, id);
            state = _state;
        }

        var offset = _config().Spelling.BadgeOffsets.TryGetValue(_app, out var saved) ? saved : null;
        var (x, y) = Badge.Center((int)rect.Left, (int)rect.Top, (int)rect.Right, (int)rect.Bottom, offset);
        _ui.BeginInvoke(() =>
        {
            if (_reviewOpen) return;
            var badge = EnsureBadge();
            badge.SetTone(state.Item1, state.Item2);
            if (badge.IsDragging) return; // don't pull it back while you're moving it
            badge.MoveCenterTo(x, y);
        });
    }

    /// <summary>The box's text, up to a little over the badge's limit.</summary>
    private static string? ReadText(AutomationElement field)
    {
        if (field.TryGetCurrentPattern(TextPattern.Pattern, out var tp))
            return ((TextPattern)tp).DocumentRange.GetText(Badge.MaxChars + 1);
        if (field.TryGetCurrentPattern(ValuePattern.Pattern, out var vp))
            return ((ValuePattern)vp).Current.Value;
        return null;
    }

    /// <summary>Runs the check on the UI thread (the Windows spell checker lives there); caller holds _gate.</summary>
    private void StartCheck(string text, int[] fieldId)
    {
        _checking = true;
        _ui.BeginInvoke(async () =>
        {
            try
            {
                var model = await _spell.ReviewAsync(text);
                lock (_gate)
                {
                    if (_fieldId is null || !fieldId.SequenceEqual(_fieldId)) return; // focus moved on meanwhile
                    if (!Badge.HasWords(_text)) return; // emptied while checking: this result is stale
                    _checkedText = text;
                    var (count, tone) = Badge.Summarize(model);
                    _state = (tone, count);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            finally
            {
                _checking = false;
            }
        });
    }

    private void Forget()
    {
        lock (_gate)
        {
            if (_fieldId is null) return;
            _field = null;
            _fieldId = null;
            _text = null;
            _checkedText = null;
        }
        HideOnUi();
    }

    private void HideOnUi() => _ui.BeginInvoke(HideBadge);

    // ------------------------------------------------------------------ UI thread

    private FieldBadge EnsureBadge()
    {
        if (_badge is not null) return _badge;
        _badge = new FieldBadge();
        _badge.Clicked += () => _ = ReviewAsync();
        _badge.Dropped += OnDropped;
        return _badge;
    }

    private void HideBadge()
    {
        if (_badge is { IsVisible: true, IsDragging: false }) _badge.Hide();
    }

    private void OnDropped(int x, int y)
    {
        string app;
        System.Windows.Rect rect;
        lock (_gate)
        {
            app = _app;
            rect = _rect;
        }
        if (app.Length == 0 || rect.IsEmpty) return;
        var offset = Badge.OffsetFor((int)rect.Left, (int)rect.Top, (int)rect.Right, (int)rect.Bottom, x, y);
        _saveOffset(app, offset);
        Log.Info($"badge moved in {app}: {offset.X},{offset.Y}");
    }

    /// <summary>Badge clicked: review the whole box and paste the fixed text back.</summary>
    private async Task ReviewAsync()
    {
        if (_reviewOpen) return;
        AutomationElement? field;
        IntPtr window;
        string? text;
        lock (_gate)
        {
            field = _field;
            window = _window;
            text = _text;
        }
        if (field is null || text is null || _badge is null) return;

        Native.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(_badge).Handle, out var b);
        var anchor = new Native.POINT { X = b.Left, Y = b.Bottom };
        if (text.Length > Badge.MaxChars)
        {
            Toast.Show($"Too much text here. Select a part and press {_config().Hotkeys.FixSpelling}.", anchor, good: false);
            return;
        }

        _reviewOpen = true;
        _badge.Hide();
        try
        {
            var model = await _spell.ReviewAsync(text);
            var improve = _config().Spelling.ImproveOn;
            if (model.Items.Count == 0 && !improve)
            {
                Toast.Show("No mistakes found", anchor);
                return;
            }

            var result = await ReviewCard.AskAsync(model, anchor, _spell.AddToDictionary, improve);

            // Back to the app and the box.
            Native.ForceForeground(window);
            await Task.Run(() =>
            {
                try { field.SetFocus(); }
                catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException) { }
            });
            await Task.Delay(120);
            if (result is null || result == model.Text) return;

            var guard = ClipboardGuard.Take();
            try
            {
                // Select everything in the box and check it is exactly the text that was reviewed.
                KeySender.Chord(KeySender.VK_A, KeySender.VK_CONTROL);
                await Task.Delay(60);
                var copied = await SpellFixer.CopyAsync();
                // The fixes go onto the copied text, so the editor gets its own line breaks and spacing back.
                var fixedText = Badge.Rebase(text, copied, model.Edits());
                if (fixedText is null)
                {
                    Log.Info($"badge fix: selection didn't match the box (box {text.Length} chars, selection {copied?.Length ?? 0}) in {KeySender.ForegroundProcessName()}");
                    KeySender.Chord(KeySender.VK_RIGHT); // drop the selection
                    Toast.Show($"Couldn't replace the text here. Select it and press {_config().Hotkeys.FixSpelling}.", anchor, good: false);
                    return;
                }
                if (fixedText == copied) return;

                ClipboardGuard.SetPrivateText(fixedText);
                await Task.Delay(30);
                KeySender.Chord(KeySender.VK_V, KeySender.VK_CONTROL);
                await Task.Delay(250);
                var summary = model.ChangeSummary().ToList();
                Toast.Show(summary.Count <= 4 ? string.Join(",  ", summary) : $"{summary.Count} fixes applied", anchor);
            }
            finally
            {
                guard.Restore();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        finally
        {
            lock (_gate) _checkedText = null; // recheck the new text
            _reviewOpen = false;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
}
