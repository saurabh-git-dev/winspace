using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using WinSpace.Core;

namespace WinSpace;

/// <summary>An app window you could record.</summary>
internal sealed record AppWindow(IntPtr Handle, string Title, PixelRect Bounds);

/// <summary>The app windows on screen, front to back: visible, not minimized, not hidden by Windows, not ours.</summary>
internal static class WindowList
{
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Native.RECT value, int size);

    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14, GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase) { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

    public static List<AppWindow> FrontToBack()
    {
        var own = (uint)Environment.ProcessId;
        var list = new List<AppWindow>();
        var text = new StringBuilder(256);
        EnumWindows((hwnd, _) =>
        {
            try
            {
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
                GetWindowThreadProcessId(hwnd, out var pid);
                if (pid == own) return true;
                var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
                if ((ex & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0) return true;
                if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0) return true; // other desktops, suspended apps
                text.Clear();
                GetClassName(hwnd, text, text.Capacity);
                if (Skip.Contains(text.ToString())) return true;
                text.Clear();
                GetWindowText(hwnd, text, text.Capacity);
                var title = text.ToString();
                if (title.Length == 0) return true;
                if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out Native.RECT r, Marshal.SizeOf<Native.RECT>()) != 0) return true;
                var bounds = new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                if (bounds.Width < 40 || bounds.Height < 40) return true;
                list.Add(new AppWindow(hwnd, title, bounds));
            }
            catch (Exception)
            {
                // skip this one
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Where a window is now (its visible frame), or null if it's gone.</summary>
    public static PixelRect? BoundsOf(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out Native.RECT r, Marshal.SizeOf<Native.RECT>()) == 0
            ? new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top)
            : null;
}
