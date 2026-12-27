using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using WinSpace.Core;

namespace WinSpace;

/// <summary>Which of Windows 11's materials a window shows behind its content.</summary>
internal enum BackdropKind
{
    /// <summary>Tinted by the wallpaper, for long-lived windows (panel, settings).</summary>
    Mica = 2,

    /// <summary>Frosted glass, for flyouts: the quick bar, which has its own light/dark setting.</summary>
    Acrylic = 3,
}

/// <summary>
/// Lets Windows draw a window's material, corners, border and shadow (DWM), the way its own windows get them.
/// The window needs a WindowChrome with GlassFrameThickness -1 and no AllowsTransparency.
/// </summary>
internal static class Backdrop
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_SYSTEMBACKDROP_TYPE = 38;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    private const int GWL_STYLE = -16;
    private const long WS_SYSMENU = 0x00080000;

    /// <summary>Backdrops need Windows 11 22H2 (build 22621); corners need Windows 11 (22000).</summary>
    public static bool Supported => Environment.OSVersion.Version.Build >= 22621;

    private static bool CornersSupported => Environment.OSVersion.Version.Build >= 22000;

    /// <summary>Sets the window up now and again whenever the theme changes.</summary>
    /// <param name="captionButtons">Windows' own minimize, maximize and close buttons (Settings); off for the bar and panel.</param>
    public static void Attach(Window window, BackdropKind kind, Func<AppearanceConfig>? look = null, bool captionButtons = false)
    {
        void Apply() => ApplyTo(window, kind, look?.Invoke());
        if (kind == BackdropKind.Acrylic) Theme.UseQuickBarColors(window);
        window.SourceInitialized += (_, _) =>
        {
            if (!captionButtons)
            {
                // The frame is Windows' (for its material, corners and shadow), but the bar and panel have no title bar buttons.
                var hwnd = new WindowInteropHelper(window).Handle;
                SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64() & ~WS_SYSMENU));
            }
            Apply();
        };
        // Over a Windows-drawn material, WPF redraws only what changed; after Hide and Show the rest would stay blank.
        window.IsVisibleChanged += (_, e) => { if (e.NewValue is true) RepaintAll(window); };
        Action onChange = () => { if (new WindowInteropHelper(window).Handle != IntPtr.Zero) Apply(); };
        Theme.Changed += onChange;
        window.Closed += (_, _) => Theme.Changed -= onChange;
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero) Apply();
    }

    /// <summary>Makes WPF draw the whole window on its next frame: a tiny opacity change marks everything as changed.</summary>
    private static void RepaintAll(Window window)
    {
        if (window.Content is not UIElement root) return;
        root.Opacity = 0.999;
        window.Dispatcher.BeginInvoke(() => root.Opacity = 1, System.Windows.Threading.DispatcherPriority.Render);
        window.Dispatcher.BeginInvoke(() => root.InvalidateVisual(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>For a window with Windows' normal frame: a dark title bar in dark mode, following theme changes.</summary>
    public static void FollowTitleBar(Window window)
    {
        void Apply()
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            var dark = Theme.IsDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        }
        window.SourceInitialized += (_, _) => Apply();
        Action onChange = Apply;
        Theme.Changed += onChange;
        window.Closed += (_, _) => Theme.Changed -= onChange;
    }

    /// <summary>Corners can change with the Appearance setting.</summary>
    public static void ApplyTo(Window window, BackdropKind kind, AppearanceConfig? look)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var source = HwndSource.FromHwnd(hwnd);
        var surface = kind == BackdropKind.Acrylic ? Surface.QuickBar : Surface.Panel;
        try
        {
            var dark = Theme.IsDarkFor(surface) ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            if (CornersSupported)
            {
                var corners = (int)(look?.CornerStyle() ?? WindowCorners.Round);
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corners, sizeof(int));
            }
            if (Supported)
            {
                var type = Theme.UseBackdrop ? (int)kind : 1; // 1: none
                DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int));
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        // See-through to the material, or Windows' solid base colour where there is none.
        var clear = Theme.UseBackdrop;
        if (source?.CompositionTarget is not null)
            source.CompositionTarget.BackgroundColor = clear ? Colors.Transparent : Theme.ColorOf("SolidBaseBrush", surface);
        window.Background = clear ? Brushes.Transparent : new SolidColorBrush(Theme.ColorOf("SolidBaseBrush", surface));
    }
}
