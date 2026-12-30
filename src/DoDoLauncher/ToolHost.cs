using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace DoDoLauncher;

/// <summary>Shows another program's main window inside this one, so the program stays the real, self-updating app.</summary>
public sealed class ToolHost : HwndHost
{
    const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    const long WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000;
    const long WS_POPUP = 0x80000000, WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000, WS_SYSMENU = 0x00080000,
        WS_MINIMIZEBOX = 0x00020000, WS_MAXIMIZEBOX = 0x00010000, WS_MAXIMIZE = 0x01000000;
    const long WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80;
    const int ParkedWidth = 1200, ParkedHeight = 700;
    const int SW_RESTORE = 9, WM_PARENTNOTIFY = 0x0210, WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_CLOSE = 0x0010;
    const uint SWP_NOZORDER = 0x4, SWP_FRAMECHANGED = 0x20, GW_OWNER = 4;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowEx(int exStyle, string className, string? title, long style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    delegate bool EnumProc(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr window);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr window);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr wide, IntPtr low);

    IntPtr _container, _tool, _holder;
    long _originalStyle;

    public bool HasTool => _tool != IntPtr.Zero && IsWindow(_tool);

    /// <summary>The program's own window, if it is showing one that can be moved in here.</summary>
    public static IntPtr FindWindow(string processName)
    {
        var ids = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName(processName))
            using (process) ids.Add(process.Id);
        var found = IntPtr.Zero;
        if (ids.Count == 0) return found;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var id);
            if (!ids.Contains(id) || !IsWindowVisible(window) || !IsMainWindow(window)) return true;
            found = window;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>
    /// A titled, unowned window that takes input. Window libraries keep untitled or click-through helper
    /// windows beside the real one, and an always-on-top window is the program's screen overlay.
    /// </summary>
    public static bool IsMainWindow(IntPtr window)
    {
        const long WS_EX_TRANSPARENT = 0x20, WS_EX_NOACTIVATE = 0x08000000;
        return GetWindow(window, GW_OWNER) == IntPtr.Zero && GetWindowTextLength(window) > 0
            && (GetWindowLongPtr(window, GWL_EXSTYLE).ToInt64() & (WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE)) == 0;
    }

    /// <summary>
    /// An invisible top-level window. A program parked under it is not shown, and it stays alive while the
    /// tab that shows it is not selected, which is when the tab's own window does not exist.
    /// </summary>
    IntPtr Holder()
    {
        if (_holder == IntPtr.Zero || !IsWindow(_holder))
            _holder = CreateWindowEx((int)WS_EX_TOOLWINDOW, "static", null, WS_POPUP, 0, 0, ParkedWidth, ParkedHeight,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_holder == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        return _holder;
    }

    /// <summary>Hides the program without closing it. Sized like a normal window, since some programs misbehave at zero size.</summary>
    void Park()
    {
        SetParent(_tool, Holder());
        SetWindowPos(_tool, IntPtr.Zero, 0, 0, ParkedWidth, ParkedHeight, SWP_NOZORDER | SWP_FRAMECHANGED);
    }

    public void Adopt(IntPtr window)
    {
        if (HasTool || window == IntPtr.Zero) return;
        _originalStyle = GetWindowLongPtr(window, GWL_STYLE).ToInt64();
        if ((_originalStyle & WS_MAXIMIZE) != 0) ShowWindow(window, SW_RESTORE);
        var style = GetWindowLongPtr(window, GWL_STYLE).ToInt64()
            & ~(WS_POPUP | WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX) | WS_CHILD;
        SetWindowLongPtr(window, GWL_STYLE, (IntPtr)style);
        if (SetParent(window, _container != IntPtr.Zero ? _container : Holder()) == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            SetWindowLongPtr(window, GWL_STYLE, (IntPtr)_originalStyle);
            throw new Win32Exception(error);
        }
        _tool = window;
        if (_container == IntPtr.Zero)
        {
            Park();
            return;
        }
        Fit(SWP_FRAMECHANGED);
        SetFocus(window);
    }

    /// <summary>Keeps the program filling the tab, also after it resizes itself.</summary>
    public void Fit(uint flags = 0)
    {
        if (!HasTool || _container == IntPtr.Zero || !GetClientRect(_container, out var area) || !GetWindowRect(_tool, out var now)) return;
        if (flags == 0 && now.Right - now.Left == area.Right && now.Bottom - now.Top == area.Bottom) return;
        SetWindowPos(_tool, IntPtr.Zero, 0, 0, area.Right, area.Bottom, SWP_NOZORDER | flags);
    }

    /// <summary>Hands the window back to the desktop and asks the program to close.</summary>
    public void CloseTool()
    {
        if (!HasTool) return;
        var window = _tool;
        _tool = IntPtr.Zero;
        SetParent(window, IntPtr.Zero);
        SetWindowLongPtr(window, GWL_STYLE, (IntPtr)_originalStyle);
        PostMessage(window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        _container = CreateWindowEx(0, "static", null, WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN, 0, 0, 0, 0,
            parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_container == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        // Coming back to the tab: the program that was parked moves back in.
        if (HasTool)
        {
            SetParent(_tool, _container);
            Fit(SWP_FRAMECHANGED);
        }
        return new HandleRef(this, _container);
    }

    protected override void DestroyWindowCore(HandleRef window)
    {
        // Leaving the tab destroys this window; the program is parked first, not closed, and not destroyed with it.
        if (HasTool) Park();
        DestroyWindow(window.Handle);
        _container = IntPtr.Zero;
    }

    protected override void OnWindowPositionChanged(System.Windows.Rect bounds)
    {
        base.OnWindowPositionChanged(bounds);
        Fit();
    }

    protected override IntPtr WndProc(IntPtr window, int message, IntPtr wide, IntPtr low, ref bool handled)
    {
        // A click inside another process's child window does not move keyboard focus by itself.
        if (message == WM_PARENTNOTIFY && HasTool && (wide.ToInt64() & 0xFFFF) is WM_LBUTTONDOWN or WM_RBUTTONDOWN) SetFocus(_tool);
        return base.WndProc(window, message, wide, low, ref handled);
    }
}
