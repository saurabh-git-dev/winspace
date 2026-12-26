using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// Watches for a double tap of one modifier key with a low-level keyboard hook.
/// The hook runs on its own thread so a busy WinSpace window can never delay your typing.
/// It only looks at key codes to see whether the next key is the same modifier;
/// it never stores, logs or blocks keys, and it ignores keys WinSpace sends itself.
/// </summary>
internal sealed class DoubleTapWatcher : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
    private const uint WM_QUIT = 0x0012;
    private const uint LLKHF_INJECTED = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode, scanCode, flags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam, lParam;
        public uint time;
        public int x, y;
        public uint lPrivate;
    }

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr hMod, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    private readonly HookProc _proc; // kept in a field so the GC cannot collect it while Windows calls it
    private readonly Dispatcher _dispatcher;
    private readonly Action _onDoubleTap;
    private volatile DoubleTapDetector? _detector;
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;

    public DoubleTapWatcher(Action onDoubleTap)
    {
        _proc = HookCallback;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _onDoubleTap = onDoubleTap;
    }

    /// <summary>Starts, changes or stops watching. Returns false if Windows refused the hook.</summary>
    public bool Configure(string setting)
    {
        var keys = DoubleTapDetector.KeysFor(setting);
        if (keys.Length == 0)
        {
            Stop();
            return true;
        }

        _detector = new DoubleTapDetector(keys);
        if (_thread is not null) return _hook != IntPtr.Zero;

        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            ready.Set();
            if (_hook == IntPtr.Zero) return;

            // Windows silently removes a low-level hook that once answered too slowly (for example while the
            // whole app paused for memory clean-up), and never says so. Re-arm it regularly so the double tap
            // keeps working; re-arming takes microseconds and loses no keys.
            var timer = SetTimer(IntPtr.Zero, IntPtr.Zero, RearmMs, IntPtr.Zero);

            // A message loop is required for low-level hooks; it runs until Stop posts WM_QUIT.
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message != WM_TIMER) continue;
                var fresh = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
                if (fresh == IntPtr.Zero) continue;
                UnhookWindowsHookEx(_hook);
                _hook = fresh;
            }
            KillTimer(IntPtr.Zero, timer);
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        })
        {
            IsBackground = true,
            Name = "WinSpace double-tap watcher",
            Priority = ThreadPriority.Highest,
        };
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(2));
        return _hook != IntPtr.Zero;
    }

    private const uint WM_TIMER = 0x0113;
    private const uint RearmMs = 20_000;

    [DllImport("user32.dll")]
    private static extern IntPtr SetTimer(IntPtr hwnd, IntPtr id, uint ms, IntPtr func);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(IntPtr hwnd, IntPtr id);

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _detector is { } detector)
        {
            var msg = wParam.ToInt32();
            var isDown = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
            if (isDown || msg is WM_KEYUP or WM_SYSKEYUP)
            {
                var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                if ((data.flags & LLKHF_INJECTED) == 0 && detector.OnKey(data.vkCode, isDown, data.time))
                    _dispatcher.BeginInvoke(_onDoubleTap); // never wait for the UI here
            }
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private void Stop()
    {
        _detector = null;
        if (_thread is null) return;
        PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(1));
        _thread = null;
    }

    public void Dispose() => Stop();
}
