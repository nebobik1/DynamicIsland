using System.Runtime.InteropServices;
using System.Text;

namespace DynamicIsland.Services;

/// <summary>
/// Detects fullscreen applications (games, fullscreen video, F11 browsers) while ignoring the desktop shell.
/// </summary>
public static class FullscreenWatcher
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private static readonly nint HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetClassName(nint hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    public static bool IsFullscreenAppActive(nint myWindowHandle)
    {
        try
        {
            nint fg = GetForegroundWindow();
            if (fg == nint.Zero || fg == myWindowHandle)
                return false;

            if (!IsWindowVisible(fg) || IsIconic(fg))
                return false;

            var cls = new StringBuilder(64);
            GetClassName(fg, cls, cls.Capacity);
            string className = cls.ToString();

            // Ignore Windows Desktop and Taskbar shell windows
            if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow")
                return false;

            if (!GetWindowRect(fg, out RECT winRect))
                return false;

            nint mon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
            if (mon == nint.Zero)
                return false;

            // Only hide when the fullscreen app is on the same monitor as the island
            nint myMon = MonitorFromWindow(myWindowHandle, MONITOR_DEFAULTTONEAREST);
            if (myMon != nint.Zero && mon != myMon)
                return false;

            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(mon, ref mi))
                return false;

            RECT monRect = mi.rcMonitor;
            return winRect.Left <= monRect.Left
                && winRect.Top <= monRect.Top
                && winRect.Right >= monRect.Right
                && winRect.Bottom >= monRect.Bottom;
        }
        catch
        {
            return false;
        }
    }

    public static void EnsureTopmostNoActivate(nint myWindowHandle)
    {
        if (myWindowHandle != nint.Zero)
            SetWindowPos(myWindowHandle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }
}
