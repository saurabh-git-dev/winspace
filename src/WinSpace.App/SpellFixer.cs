using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// The fix-spelling hotkey. Copies the selection (or selects the word before the cursor), works out
/// fixes word by word, asks with a small pop-up only when it is unsure, pastes the result,
/// shows what changed, and puts the clipboard back as it was.
/// </summary>
internal sealed class SpellFixer : IDisposable
{
    private readonly Func<AppConfig> _config;
    private readonly Action<string> _rememberWord;
    private readonly Task<(WordFrequency Words, Dictionary<string, string[]> Common)> _data;
    private WindowsSpellChecker? _windows;
    private readonly HarperClient _harper = new();

    public void Dispose() => _harper.Dispose();
    private SmartSpeller? _speller;
    private bool _busy;

    public SpellFixer(Func<AppConfig> config, Action<string> rememberWord)
    {
        _config = config;
        _rememberWord = rememberWord;
        // About 80,000 words: load in the background so start-up stays instant.
        _data = Task.Run(() => (WordFrequency.LoadEnglish(), CommonMisspellings.LoadEnglish()));
        Reload();
        // Warm up once the words are loaded, so the first fix doesn't pay for building the speller
        // and starting the Windows spell checker (which made the very first Ctrl+Shift+Z miss).
        _data.ContinueWith(_ => WarmUp(), System.Threading.CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public string EngineName { get; private set; } = "";

    /// <summary>Picks up changed settings (typos, never-change words, language).</summary>
    public void Reload()
    {
        if (!_config().Spelling.Enabled) _harper.Stop(); // the grammar helper starts again on the next check
        lock (_gate)
        {
            _windows = WindowsSpellChecker.TryCreate(_config().Spelling.Language);
            _speller = null;
        }
        EngineName = "word list + common typos" + (_windows is null ? "" : $" + Windows spell checker ({_windows.Language})");
    }

    private SmartSpeller Speller()
    {
        if (_speller is not null) return _speller;
        var (words, common) = _data.GetAwaiter().GetResult(); // runs on the thread pool, so waiting is safe
        var spelling = _config().Spelling;
        var windows = _windows;
        _speller = new SmartSpeller(words, common, spelling.Typos, spelling.NeverChange,
            windows is null ? null : windows.IsCorrect,
            windows is null ? null : windows.Suggest);
        return _speller;
    }

    private readonly object _gate = new();

    private void WarmUp()
    {
        if (!_config().Spelling.Enabled) return;
        try
        {
            lock (_gate)
            {
                Speller().CheckWord("speling");
                _windows?.IsCorrect("hello");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>For the hover check (any thread): the problem with one word, or null when it is fine or not ready yet.</summary>
    public WordIssue? CheckWord(string word)
    {
        if (!_data.IsCompletedSuccessfully) return null;
        lock (_gate) return Speller().CheckWord(word);
    }

    /// <summary>"Add to my dictionary": never flag the word again, here, in Windows and in settings.</summary>
    public void AddToDictionary(string word)
    {
        lock (_gate) Speller().Ignore(word);
        _windows?.AddWord(word);
        _rememberWord(word);
    }

    /// <summary>Spelling and grammar for a whole piece of text. Call on the UI thread (the Windows spell checker lives there).</summary>
    public async Task<ReviewModel> ReviewAsync(string text)
    {
        if (!_data.IsCompleted) await _data;
        var spelling = CheckText(text);
        var grammar = _config().Spelling.GrammarOn
            ? await Task.Run(() => _harper.CheckAsync(text))
            : Array.Empty<GrammarFinding>();
        return ReviewModel.Build(text, spelling, grammar);
    }

    private List<WordIssue> CheckText(string text)
    {
        lock (_gate) return Speller().Check(text).ToList();
    }

    /// <summary>Text report used by "WinSpace.exe --fix-text".</summary>
    public string Describe(string text)
    {
        var issues = CheckText(text);
        var fixedText = SmartSpeller.Apply(text, issues.Where(i => i.Verdict == Verdict.Fixed).Select(i => new TextEdit(i.Start, i.Length, i.Fix!)));
        var sb = new StringBuilder();
        sb.AppendLine($"engine: {EngineName}");
        sb.AppendLine($"input:  {text}");
        sb.AppendLine($"output: {fixedText}");
        foreach (var i in issues)
            sb.AppendLine(i.Verdict switch
            {
                Verdict.Fixed => $"  fixed  {i.Word} -> {i.Fix}  ({i.Source})",
                Verdict.Choose => $"  ask    {i.Word} -> {string.Join(" / ", i.Choices)}  ({i.Source})",
                _ => $"  none   {i.Word}",
            });

        // Grammar (Harper), run off this thread so its replies can arrive.
        var watch = Stopwatch.StartNew();
        var grammar = Task.Run(() => _harper.CheckAsync(text, 8000)).GetAwaiter().GetResult();
        sb.AppendLine($"grammar ({(HarperClient.IsAvailable ? "Harper" : "Harper missing")}, {watch.ElapsedMilliseconds} ms):");
        foreach (var g in grammar)
            sb.AppendLine($"  [{g.Rule}] '{text.Substring(g.Start, g.Length)}' -> {string.Join(" / ", g.Suggestions)}  : {g.Message}");
        var model = ReviewModel.Build(text, issues, grammar);
        sb.AppendLine($"review: {model.Result()}  (needs card: {!model.AllSure})");
        return sb.ToString();
    }

    public async Task FixAsync()
    {
        if (_busy) return;
        _busy = true;
        ClipboardGuard? guard = null;
        var target = Native.GetForegroundWindow();
        var anchor = Native.CaretOrCursor(target);
        try
        {
            var app = KeySender.ForegroundProcessName();
            if (app is not null && _config().Spelling.ExcludedApps.Contains(app, StringComparer.OrdinalIgnoreCase))
            {
                Toast.Show($"Spelling fix is off in {app}", anchor, good: false);
                return;
            }

            if (!await KeySender.WaitForModifiersReleasedAsync())
            {
                Toast.Show("Let go of the keys and try again", anchor, good: false);
                return;
            }

            if (!_data.IsCompleted) await _data;
            guard = ClipboardGuard.Take();

            // 1. Is something selected?
            var text = await CopyAsync();
            var lastWordMode = string.IsNullOrEmpty(text) || TextCorrector.LooksLikeWholeLineCopy(text);

            // 2. If not, select back from the cursor until the selection holds a word ("word." and "(word)" included).
            if (lastWordMode)
            {
                text = null;
                for (var step = 0; step < 3; step++)
                {
                    KeySender.Chord(KeySender.VK_LEFT, KeySender.VK_CONTROL, KeySender.VK_SHIFT);
                    await Task.Delay(25);
                    var selected = await CopyAsync();
                    if (string.IsNullOrEmpty(selected) || selected.Contains('\n')) break;
                    if (selected.Any(char.IsLetter))
                    {
                        text = selected;
                        break;
                    }
                }
                if (text is null)
                {
                    KeySender.Chord(KeySender.VK_RIGHT);
                    Toast.Show("Nothing to fix here. Select some text first.", anchor, good: false);
                    return;
                }
            }

            var (body, trailing) = TextCorrector.SplitTrailingWhitespace(text!);

            // 3a. A selection: spelling and grammar together; the review card opens only when something needs a look.
            if (!lastWordMode)
            {
                var grammar = _config().Spelling.GrammarOn
                    ? await Task.Run(() => _harper.CheckAsync(body))
                    : Array.Empty<GrammarFinding>();
                var model = ReviewModel.Build(body, CheckText(body), grammar);
                var improve = _config().Spelling.ImproveOn;
                if (model.Items.Count == 0 && !improve)
                {
                    Toast.Show("No mistakes found", anchor);
                    return;
                }

                string? result;
                if (model.AllSure && model.Items.Count > 0)
                {
                    result = model.Result();
                }
                else
                {
                    result = await ReviewCard.AskAsync(model, anchor, AddToDictionary, improve);
                    Native.ForceForeground(target); // back to the app that still has the selection
                    await Task.Delay(80);
                    if (result is null) return; // cancelled
                }

                if (result == body)
                {
                    Toast.Show("Nothing changed", anchor);
                    return;
                }
                ClipboardGuard.SetPrivateText(result + trailing);
                await Task.Delay(30);
                KeySender.Chord(KeySender.VK_V, KeySender.VK_CONTROL);
                await Task.Delay(250);
                var summary = model.ChangeSummary().ToList();
                Toast.Show(summary.Count <= 4 ? string.Join(",  ", summary) : $"{summary.Count} fixes applied", anchor);
                return;
            }

            // 3b. One word: fix it, asking only when unsure.
            var edits = new List<TextEdit>();
            var changes = new List<string>();
            var notes = new List<string>();
            var asked = false;

            foreach (var issue in CheckText(body))
            {
                switch (issue.Verdict)
                {
                    case Verdict.Fixed:
                        edits.Add(new TextEdit(issue.Start, issue.Length, issue.Fix!));
                        changes.Add($"{issue.Word} → {issue.Fix}");
                        break;

                    case Verdict.Choose:
                    case Verdict.NoSuggestion: // still offer "Add to my dictionary" (tech words, names)
                        asked = true;
                        var choice = await ChoicePopup.AskAsync(issue.Word, issue.Choices, anchor);
                        if (choice.Kind == ChoiceKind.Replace && choice.Word is not null)
                        {
                            edits.Add(new TextEdit(issue.Start, issue.Length, choice.Word));
                            changes.Add($"{issue.Word} → {choice.Word}");
                        }
                        else if (choice.Kind == ChoiceKind.AddToDictionary)
                        {
                            AddToDictionary(issue.Word);
                            notes.Add($"“{issue.Word}” added to your dictionary");
                        }
                        break;
                }
            }

            if (asked)
            {
                Native.ForceForeground(target); // back to the app with the selection
                await Task.Delay(80);
            }

            if (edits.Count == 0)
            {
                if (lastWordMode) KeySender.Chord(KeySender.VK_RIGHT); // drop the selection, caret back at the end
                Toast.Show(notes.Count > 0 ? Capitalise(string.Join(" · ", notes)) : "No mistakes found", anchor, good: notes.Count == 0);
                return;
            }

            // 4. Paste the fixed text over the selection.
            ClipboardGuard.SetPrivateText(SmartSpeller.Apply(body, edits) + trailing);
            await Task.Delay(30);
            KeySender.Chord(KeySender.VK_V, KeySender.VK_CONTROL);
            await Task.Delay(250); // let the app read the clipboard before it is restored

            Toast.Show(string.Join(",  ", changes) + (notes.Count > 0 ? "  ·  " + string.Join(" · ", notes) : ""), anchor);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Toast.Show("Spelling fix failed: " + ex.Message, anchor, good: false);
        }
        finally
        {
            guard?.Restore();
            _busy = false;
        }
    }

    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>Sends Ctrl+C and returns the copied text, or null when nothing was copied.</summary>
    internal static async Task<string?> CopyAsync()
    {
        var before = KeySender.GetClipboardSequenceNumber();
        KeySender.Chord(KeySender.VK_C, KeySender.VK_CONTROL);
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 800) // Electron apps (Claude, Slack, VS Code) can be slow to copy the first time
        {
            await Task.Delay(15);
            if (KeySender.GetClipboardSequenceNumber() == before) continue;
            await Task.Delay(15);
            for (var i = 0; ; i++)
            {
                try
                {
                    return Clipboard.ContainsText() ? Clipboard.GetText() : null;
                }
                catch (COMException) when (i < 5)
                {
                    await Task.Delay(30); // another app has the clipboard open
                }
            }
        }
        return null;
    }
}
