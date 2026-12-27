using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WinSpace.Core;

namespace WinSpace;

/// <summary>Which part of WinSpace a window belongs to: each has its own light/dark setting.</summary>
internal enum Surface
{
    /// <summary>The panel, Settings and WinSpace's pop-ups: the app-wide colours.</summary>
    Panel,

    /// <summary>The quick bar: its own colours, set on the window.</summary>
    QuickBar,
}

/// <summary>
/// Windows 11's look: light or dark (following Windows, or as set, separately for the panel and the quick bar),
/// your accent colour, and the Fluent palette, put into resources as brushes. Everything uses them as
/// DynamicResource, so a change in Windows (theme, accent, transparency effects) shows at once in open windows.
/// </summary>
internal static class Theme
{
    /// <summary>The panel's (and app-wide) mode.</summary>
    public static bool IsDark => PanelDark;

    public static bool PanelDark { get; private set; } = true;
    public static bool QuickBarDark { get; private set; } = true;

    public static bool IsDarkFor(Surface surface) => surface == Surface.QuickBar ? QuickBarDark : PanelDark;

    /// <summary>Mica and acrylic are on: Windows 11 22H2 or later, transparency effects on, and the setting on.</summary>
    public static bool UseBackdrop { get; private set; }

    /// <summary>For pictures (snapshot mode): solid windows, since a picture can't show what's behind.</summary>
    public static bool ForceSolid { get; set; }

    /// <summary>After the brushes change; windows re-apply their backdrop and dark title bar.</summary>
    public static event Action? Changed;

    private static AppearanceConfig _look = new();
    private static DispatcherTimer? _debounce;
    private static bool _listening, _applied;
    private static string _state = "";
    private static readonly List<WeakReference<FrameworkElement>> QuickBarRoots = new();

    /// <summary>Applies the look; call at startup and when settings change.</summary>
    public static void Apply(AppearanceConfig look)
    {
        _look = look;
        Refresh();
        if (_listening) return;
        _listening = true;
        // Theme, accent and transparency changes in Windows Settings all arrive as a preference change.
        SystemEvents.UserPreferenceChanged += (_, _) => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _debounce ??= new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (s, _) =>
            {
                ((DispatcherTimer)s!).Stop();
                Refresh();
            }, Application.Current.Dispatcher);
            _debounce.Stop();
            _debounce.Start();
        });
    }

    /// <summary>For pictures of both themes: set light or dark directly, for every surface.</summary>
    public static void ApplyForSnapshot(bool dark)
    {
        ForceSolid = true;
        var mode = dark ? ColorMode.Dark : ColorMode.Light;
        _look = new AppearanceConfig { PanelTheme = mode, QuickBarTheme = mode };
        Refresh();
    }

    /// <summary>Gives a window (the quick bar) the quick bar's colours, now and on every change.</summary>
    public static void UseQuickBarColors(FrameworkElement window)
    {
        QuickBarRoots.Add(new WeakReference<FrameworkElement>(window));
        if (_applied) Fill(window.Resources, QuickBarDark);
    }

    private static void Refresh()
    {
        var windowsDark = WindowsIsDark();
        var panelDark = AppearanceConfig.IsDark(_look.PanelTheme, windowsDark);
        var barDark = AppearanceConfig.IsDark(_look.QuickBarTheme, windowsDark);
        var backdrop = !ForceSolid && _look.Transparency && Backdrop.Supported && TransparencyEffectsOn();
        var state = $"{panelDark}|{barDark}|{backdrop}|{ReadAccent(true)}|{ReadAccent(false)}";
        if (_applied && state == _state) return;
        _applied = true;
        _state = state;
        PanelDark = panelDark;
        QuickBarDark = barDark;
        UseBackdrop = backdrop;
        Fill(Application.Current.Resources, panelDark);
        QuickBarRoots.RemoveAll(r => !r.TryGetTarget(out _));
        foreach (var r in QuickBarRoots)
            if (r.TryGetTarget(out var e)) Fill(e.Resources, barDark);
        Changed?.Invoke();
    }

    private static void Fill(ResourceDictionary resources, bool dark)
    {
        foreach (var (key, color) in Palette(dark, ReadAccent(dark), UseBackdrop))
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            resources[key] = brush;
        }
    }

    /// <summary>A brush from the panel's (app-wide) theme, for UI built in code.</summary>
    public static Brush Brush(string key)
    {
        if (!_applied) Refresh(); // asked before Apply (tiles are built while settings load): defaults for now
        return (Brush)Application.Current.FindResource(key);
    }

    /// <summary>A colour from a surface's theme.</summary>
    public static Color ColorOf(string key, Surface surface = Surface.Panel)
    {
        if (!_applied) Refresh();
        foreach (var (k, c) in Palette(IsDarkFor(surface), ReadAccent(IsDarkFor(surface)), UseBackdrop))
            if (k == key) return c;
        return Colors.Transparent;
    }

    /// <summary>The Fluent (WinUI 3) values for each brush the app uses.</summary>
    internal static IEnumerable<(string Key, Color Color)> Palette(bool dark, Color accent, bool backdrop)
    {
        Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        Color A(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);
        Color D(uint darkValue, uint lightValue) => C(dark ? darkValue : lightValue);

        // The window itself: see-through over Mica/acrylic, else Windows' solid base colour.
        var solidBase = D(0xFF202020, 0xFFF3F3F3);
        yield return ("WindowBrush", backdrop ? Colors.Transparent : solidBase);
        yield return ("SolidBaseBrush", solidBase);
        // The quick bar: Windows' flyout tint over acrylic (raw acrylic alone washes out over bright windows).
        yield return ("BarBrush", backdrop ? D(0xD92C2C2C, 0xD9F9F9F9) : D(0xFF2C2C2C, 0xFFF9F9F9));
        // Flyouts drawn by WinSpace itself (toasts, menus, pop-ups): Windows' solid flyout colour.
        yield return ("SurfaceBrush", D(0xFF2C2C2C, 0xFFF9F9F9));
        // The content area on Mica (Settings' page area).
        yield return ("LayerBrush", D(0x4C3A3A3A, 0x80FFFFFF));
        yield return ("CardBrush", D(0x0DFFFFFF, 0xB3FFFFFF));
        yield return ("CardHoverBrush", D(0x14FFFFFF, 0xFFF9F9F9));
        yield return ("CardStrokeBrush", D(0x19000000, 0x0F000000));
        yield return ("StrokeBrush", D(0x15FFFFFF, 0x14000000));
        yield return ("StrongStrokeBrush", D(0x8BFFFFFF, 0x72000000));
        yield return ("HoverBrush", D(0x0FFFFFFF, 0x09000000));
        yield return ("PressBrush", D(0x0AFFFFFF, 0x06000000));
        yield return ("FieldBrush", D(0x0FFFFFFF, 0xB3FFFFFF));
        yield return ("FieldHoverBrush", D(0x15FFFFFF, 0x80F9F9F9));
        yield return ("FieldFocusBrush", D(0xB31E1E1E, 0xFFFFFFFF));
        yield return ("FieldStroke", D(0x12FFFFFF, 0x0F000000));
        yield return ("TextBrush", D(0xFFFFFFFF, 0xE4000000));
        yield return ("SubtleTextBrush", D(0xC5FFFFFF, 0x9E000000));
        yield return ("FaintTextBrush", D(0x87FFFFFF, 0x72000000));
        yield return ("AccentBrush", accent);
        yield return ("AccentSoftBrush", A(accent, 0x2E));
        yield return ("AccentBorderBrush", A(accent, 0x80));
        yield return ("OnAccentBrush", D(0xFF000000, 0xFFFFFFFF));
        yield return ("RunningBrush", D(0xFF6CCB5F, 0xFF0F7B0F));
        yield return ("DangerBrush", D(0xFFFF99A4, 0xFFC42B1C));
        yield return ("RecordBrush", D(0xFFF04E4E, 0xFFC42B1C));
        yield return ("FolderGlyphBrush", D(0xFFFFD35C, 0xFFB88200));
        yield return ("ProjectGlyphBrush", D(0xFF4CC2FF, 0xFF0067C0));
        yield return ("AppGlyphBrush", D(0xFFC9A8FF, 0xFF7A4FC4));
        yield return ("LinkGlyphBrush", D(0xFF7FE0C4, 0xFF00796B));
        yield return ("GitBrush", D(0xFFF0743A, 0xFFC84F00));
        yield return ("GitCountBrush", D(0xFFD4C8FF, 0xFF5B3FA8));
        yield return ("GitChipBrush", D(0x14FFFFFF, 0x0A000000));
        yield return ("GitAttentionBrush", D(0x2EA78BFA, 0x1F7A4FC4));
        yield return ("ScrollThumbBrush", D(0x8BFFFFFF, 0x72000000));
        yield return ("SwitchOffKnobBrush", D(0xCCFFFFFF, 0x9E000000));
        yield return ("ThumbBackBrush", D(0x33000000, 0x0F000000));
        yield return ("TooltipBrush", D(0xFF2C2C2C, 0xFFF9F9F9));
    }

    // ---------------------------------------------------------------- what Windows says

    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool WindowsIsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Personalize);
            return key?.GetValue("AppsUseLightTheme") is not int light || light == 0;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static bool TransparencyEffectsOn()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Personalize);
            return key?.GetValue("EnableTransparency") is not int on || on != 0;
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>Your accent colour, in the shade Windows itself uses for this theme (lighter on dark, darker on light).</summary>
    private static Color ReadAccent(bool dark)
    {
        try
        {
            var ui = new Windows.UI.ViewManagement.UISettings();
            var c = ui.GetColorValue(dark ? Windows.UI.ViewManagement.UIColorType.AccentLight2 : Windows.UI.ViewManagement.UIColorType.AccentDark1);
            return Color.FromRgb(c.R, c.G, c.B);
        }
        catch (Exception)
        {
            return dark ? Color.FromRgb(0x4C, 0xC2, 0xFF) : Color.FromRgb(0x00, 0x5F, 0xB8);
        }
    }
}
