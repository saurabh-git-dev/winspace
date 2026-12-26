using System;
using System.Collections.Generic;
using System.Windows.Interop;
using WinSpace.Core;

namespace WinSpace;

/// <summary>System-wide hotkeys, received on a hidden message-only window.</summary>
internal sealed class HotkeyManager : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _actions = new();
    private int _nextId = 0x5100;

    public HotkeyManager()
    {
        var p = new HwndSourceParameters("WinSpaceHotkeys") { ParentWindow = Native.HWND_MESSAGE, Width = 0, Height = 0 };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    /// <summary>Registers a hotkey; returns false if the text is invalid or another app already owns it.</summary>
    public bool Register(string text, Action action)
    {
        if (!HotkeyParser.TryParse(text, out var hk)) return false;
        var id = _nextId++;
        if (!Native.RegisterHotKey(_source.Handle, id, (uint)hk.Modifiers | Native.MOD_NOREPEAT, hk.VirtualKey)) return false;
        _actions[id] = action;
        return true;
    }

    public void UnregisterAll()
    {
        foreach (var id in _actions.Keys) Native.UnregisterHotKey(_source.Handle, id);
        _actions.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            action();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
