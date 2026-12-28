using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DoDoLauncher;

/// <summary>
/// Makes another program's main window invisible from the moment it is created, so it does not flash on
/// the desktop before being moved into the launcher.
/// </summary>
public sealed class WindowVeil : IDisposable
{
    const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    const long WS_CAPTION = 0x00C00000, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
    const uint EVENT_OBJECT_CREATE = 0x8000, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_LOCATIONCHANGE = 0x800B, GA_ROOT = 2;
    const int NULLREGION = 1;

    [StructLayout(LayoutKind.Sequential)]
    struct Box { public int Left, Top, Right, Bottom; }

    delegate void WinEvent(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time);

    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
    [DllImport("user32.dll")] static extern int GetWindowRgnBox(IntPtr window, out Box box);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    readonly string _processName;
    readonly Func<bool> _wanted;
    readonly WinEvent _callback;
    readonly IntPtr _hook;
    readonly Dictionary<IntPtr, (long Style, Stopwatch Since)> _veiled = [];

    /// <summary>Must be created on a thread that pumps messages.</summary>
    public WindowVeil(string processName, Func<bool> wanted)
    {
        _processName = processName;
        _wanted = wanted;
        _callback = OnEvent;
        _hook = SetWinEventHook(EVENT_OBJECT_CREATE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _callback, 0, 0, 0);
    }

    void OnEvent(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time)
    {
        if (objectId != 0 || childId != 0 || window == IntPtr.Zero) return;
        // The program can reshape the window while showing itself, which would drop the veil.
        if (_veiled.ContainsKey(window))
        {
            Apply(window);
            return;
        }
        if (type is not (EVENT_OBJECT_CREATE or EVENT_OBJECT_SHOW) || !_wanted()) return;
        if (GetAncestor(window, GA_ROOT) != window || (GetWindowLongPtr(window, GWL_STYLE).ToInt64() & WS_CAPTION) != WS_CAPTION) return;
        // Leaves helper windows and the screen overlay alone.
        if (!ToolHost.IsMainWindow(window)) return;
        var style = GetWindowLongPtr(window, GWL_EXSTYLE).ToInt64();
        GetWindowThreadProcessId(window, out var id);
        try
        {
            using var process = Process.GetProcessById(id);
            if (!process.ProcessName.Equals(_processName, StringComparison.OrdinalIgnoreCase)) return;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return; }

        _veiled[window] = (style, Stopwatch.StartNew());
        Apply(window);
    }

    // An empty window region draws nothing, and unlike transparency it survives the program resetting its styles.
    static void Apply(IntPtr window)
    {
        var style = GetWindowLongPtr(window, GWL_EXSTYLE).ToInt64();
        // Keeps the window off the taskbar while it is still on the desktop.
        var tool = style & ~WS_EX_APPWINDOW | WS_EX_TOOLWINDOW;
        if (tool != style) SetWindowLongPtr(window, GWL_EXSTYLE, (IntPtr)tool);
        if (GetWindowRgnBox(window, out _) != NULLREGION) SetWindowRgn(window, CreateRectRgn(0, 0, 0, 0), true);
    }

    public static bool IsVeiled(IntPtr window) => GetWindowRgnBox(window, out _) == NULLREGION;

    public void Reveal(IntPtr window)
    {
        if (!_veiled.Remove(window, out var was) || !IsWindow(window)) return;
        const long ours = WS_EX_APPWINDOW | WS_EX_TOOLWINDOW;
        var now = GetWindowLongPtr(window, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(window, GWL_EXSTYLE, (IntPtr)(now & ~ours | was.Style & ours));
        SetWindowRgn(window, IntPtr.Zero, true);
    }

    /// <summary>A window that never got moved in must not stay invisible.</summary>
    public void RevealStale(TimeSpan limit)
    {
        foreach (var window in _veiled.Where(v => v.Value.Since.Elapsed > limit).Select(v => v.Key).ToList()) Reveal(window);
    }

    public void Dispose()
    {
        foreach (var window in _veiled.Keys.ToList()) Reveal(window);
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
    }
}
