using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace LaunchDeck.UI.Interop;

/// <summary>
/// Win32 topmost &amp; multi-monitor geometry helpers that preserve WPF layout coordinates.
/// </summary>
public static partial class Win32Topmost
{
    private static readonly nint HwndTopMost = new(-1);
    private const uint SwpNosize = 0x0001;
    private const uint SwpNomove = 0x0002;
    private const uint SwpNoactivate = 0x0010;
    private const uint SwpShowwindow = 0x0040;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExAppWindow = 0x00040000L;

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int cbSize;
        public Win32Rect rcMonitor;
        public Win32Rect rcWork;
        public uint dwFlags;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(Win32Point pt, uint dwFlags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint hMonitor, ref MonitorInfo lpmi);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static partial nint GetWindowLongPtrW(nint hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static partial nint SetWindowLongPtrW(nint hWnd, int nIndex, nint dwNewLong);

    /// <summary>
    /// Marks the window as a Win32 tool window so it does not appear in Alt+Tab.
    /// </summary>
    public static void HideFromAltTab(Window window)
    {
        nint hwnd = GetWindowHandle(window);
        if (hwnd == nint.Zero)
        {
            return;
        }
        long exStyle = GetWindowLongPtrW(hwnd, GwlExStyle).ToInt64();
        exStyle = (exStyle | WsExToolWindow) & ~WsExAppWindow;
        SetWindowLongPtrW(hwnd, GwlExStyle, new nint(exStyle));
    }

    public static nint GetWindowHandle(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return new WindowInteropHelper(window).Handle;
    }

    public static nint GetForegroundWindowHandle() => GetForegroundWindow();

    /// <summary>
    /// Enforces HWND_TOPMOST via SetWindowPos without modifying WPF Left/Top geometry.
    /// </summary>
    public static bool ApplyTopmost(Window window)
    {
        nint hwnd = GetWindowHandle(window);
        if (hwnd == nint.Zero)
        {
            return false;
        }
        return SetWindowPos(hwnd, HwndTopMost, 0, 0, 0, 0, SwpNomove | SwpNosize | SwpNoactivate | SwpShowwindow);
    }

    public static Rect GetVirtualScreenBounds()
    {
        return new Rect(
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);
    }

    public static Rect GetWorkAreaForPoint(Point dipPoint, Window? referenceWindow = null)
    {
        double scaleX = 1.0;
        double scaleY = 1.0;
        if (referenceWindow is not null)
        {
            var source = PresentationSource.FromVisual(referenceWindow);
            if (source?.CompositionTarget is not null)
            {
                scaleX = source.CompositionTarget.TransformToDevice.M11;
                scaleY = source.CompositionTarget.TransformToDevice.M22;
            }
        }

        var pt = new Win32Point
        {
            X = (int)Math.Round(dipPoint.X * scaleX),
            Y = (int)Math.Round(dipPoint.Y * scaleY)
        };

        nint hMon = MonitorFromPoint(pt, MonitorDefaultToNearest);
        if (hMon != nint.Zero)
        {
            var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfoW(hMon, ref info))
            {
                return new Rect(
                    info.rcWork.Left / scaleX,
                    info.rcWork.Top / scaleY,
                    (info.rcWork.Right - info.rcWork.Left) / scaleX,
                    (info.rcWork.Bottom - info.rcWork.Top) / scaleY);
            }
        }

        return SystemParameters.WorkArea;
    }
}
