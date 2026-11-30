using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Vocabula.Ui;

/// <summary>
/// Keeps a window on the monitor it is on (#26, TDD 2).  Windows keeps a window's size in scaled units when it moves to
/// a monitor with different display scaling, so on one with higher scaling it grows in pixels and can spread onto the
/// monitors beside it.  After such a move (once the drag ends, or at once when the window was moved another way, or a
/// monitor's scaling changed) and when the window first appears, the window is fitted to the working area of its
/// monitor: made no larger than it and moved inside its edges, and its minimum size lowered to it so that it can fit.
/// A maximised window is left to Windows.  The work is in screen pixels, the one measure shared by every monitor.
/// </summary>
public static class WindowFit
{
    private const int WmEnterSizeMove = 0x0231, WmExitSizeMove = 0x0232, WmDpiChanged = 0x02E0;

    /// <summary>
    /// Follows <paramref name="window"/>: <paramref name="minWidth"/> and <paramref name="minHeight"/> (in scaled units)
    /// are the smallest it is made on a monitor with room for them.
    /// </summary>
    public static void Attach(Window window, double minWidth, double minHeight)
    {
        var moving = false;
        var pending = false;
        void Fit() => FitToMonitor(window, minWidth, minHeight);

        window.SourceInitialized += (_, _) =>
        {
            if (HwndSource.FromHwnd(new WindowInteropHelper(window).Handle) is not { } source) return;
            source.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                switch (msg)
                {
                    case WmEnterSizeMove:
                        moving = true;
                        break;
                    case WmExitSizeMove:
                        moving = false;
                        if (pending)
                        {
                            pending = false;
                            window.Dispatcher.BeginInvoke(Fit, System.Windows.Threading.DispatcherPriority.Background);
                        }
                        break;
                    case WmDpiChanged:
                        // During a drag the window may cross several monitors: it is fitted where it is let go.
                        if (moving) pending = true;
                        else window.Dispatcher.BeginInvoke(Fit, System.Windows.Threading.DispatcherPriority.Background);
                        break;
                }
                return IntPtr.Zero;
            });
        };
        // A remembered size may no longer fit (another monitor, or other scaling since).
        window.Loaded += (_, _) => Fit();
    }

    /// <summary>Fits the window to its monitor's working area, as described above.</summary>
    public static void FitToMonitor(Window window, double minWidth, double minHeight)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return;
        var work = info.Work;
        var dpi = VisualTreeHelper.GetDpi(window);

        // The minimum size, in scaled units, never more than the monitor holds.
        window.MinWidth = Math.Min(minWidth, Math.Max(200, work.Width / dpi.DpiScaleX));
        window.MinHeight = Math.Min(minHeight, Math.Max(150, work.Height / dpi.DpiScaleY));

        if (window.WindowState != WindowState.Normal || !GetWindowRect(hwnd, out var r)) return;
        var width = Math.Min(r.Width, work.Width);
        var height = Math.Min(r.Height, work.Height);
        var left = Math.Clamp(r.Left, work.Left, work.Right - width);
        var top = Math.Clamp(r.Top, work.Top, work.Bottom - height);
        if (width == r.Width && height == r.Height && left == r.Left && top == r.Top) return;
        SetWindowPos(hwnd, IntPtr.Zero, left, top, width, height, SwpNoZOrder | SwpNoActivate);
    }

    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rectangle
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rectangle Monitor;
        public Rectangle Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rectangle rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
}
