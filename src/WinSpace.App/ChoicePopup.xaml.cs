using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace WinSpace;

public enum ChoiceKind { Replace, Keep, AddToDictionary }

public sealed record ChoiceResult(ChoiceKind Kind, string? Word = null);

/// <summary>Small list of fixes shown next to the text: 1-5 or Enter picks, A adds to dictionary, Esc keeps.</summary>
public partial class ChoicePopup : Window
{
    private readonly TaskCompletionSource<ChoiceResult> _result = new();
    private readonly IReadOnlyList<string> _choices;
    private readonly Native.POINT _anchor;

    private ChoicePopup(string word, IReadOnlyList<string> choices, Native.POINT anchor)
    {
        _choices = choices;
        _anchor = anchor;
        InitializeComponent();
        WordText.Text = word;
        HintText.Text = choices.Count == 0 ? "  not in the dictionary" : "  pick a word";
        AddLabel.Text = $"Add “{word}” to my dictionary";
        ChoiceList.ItemsSource = choices.Select((c, i) => new
        {
            Index = i,
            Key = (i + 1).ToString(),
            Word = c,
            Weight = i == 0 ? FontWeights.SemiBold : FontWeights.Normal,
        }).ToList();
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => Finish(new ChoiceResult(ChoiceKind.Keep));
        Loaded += (_, _) => Place();
    }

    /// <summary>Shows the pop-up near <paramref name="anchor"/> (screen pixels) and waits for a choice.</summary>
    internal static Task<ChoiceResult> AskAsync(string word, IReadOnlyList<string> choices, Native.POINT anchor)
    {
        var popup = new ChoicePopup(word, choices, anchor);
        popup.Opacity = 0;
        popup.Show();
        return popup._result.Task;
    }

    /// <summary>For snapshot mode: the pop-up's content without showing it.</summary>
    internal static FrameworkElement ContentForSnapshot(string word, IReadOnlyList<string> choices) =>
        (FrameworkElement)new ChoicePopup(word, choices, default).Content;

    private void Place()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.GetWindowRect(hwnd, out var rect);
        var w = rect.Right - rect.Left;
        var h = rect.Bottom - rect.Top;
        var work = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(_anchor.X, _anchor.Y)).WorkingArea;
        var x = Math.Clamp(_anchor.X - 16, work.Left, Math.Max(work.Left, work.Right - w));
        var y = _anchor.Y + 4;
        if (y + h > work.Bottom) y = _anchor.Y - h - 28; // above the line if there is no room below
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - h));
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
        Opacity = 1;
        Native.ForceForeground(hwnd);
        Activate();
        Focus();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var n = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 : -1;
        if (n >= 0 && n < _choices.Count) Finish(new ChoiceResult(ChoiceKind.Replace, _choices[n]));
        else if (e.Key == Key.Enter && _choices.Count > 0) Finish(new ChoiceResult(ChoiceKind.Replace, _choices[0]));
        else if (e.Key == Key.A) Finish(new ChoiceResult(ChoiceKind.AddToDictionary));
        else if (e.Key == Key.Escape) Finish(new ChoiceResult(ChoiceKind.Keep));
        else return;
        e.Handled = true;
    }

    private void Choice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int i }) Finish(new ChoiceResult(ChoiceKind.Replace, _choices[i]));
    }

    private void Add_Click(object sender, RoutedEventArgs e) => Finish(new ChoiceResult(ChoiceKind.AddToDictionary));
    private void Keep_Click(object sender, RoutedEventArgs e) => Finish(new ChoiceResult(ChoiceKind.Keep));

    private void Finish(ChoiceResult result)
    {
        if (!_result.TrySetResult(result)) return;
        Close();
    }
}
