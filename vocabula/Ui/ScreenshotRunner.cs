using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Vocabula.Ui;

/// <summary>
/// "--screenshot file.png": open without taking focus and behind other windows, draw about 120 frames, save the
/// window's picture and exit.  "--scale 2" draws the picture at twice the resolution, to check that everything is
/// vector and stays sharp at high scaling.  "--a11y-report file.txt" runs the same way and writes the accessibility
/// report instead (<see cref="AccessibilityReport"/>), in front, since following the Tab key needs an active window.
/// </summary>
public static class ScreenshotRunner
{
    private const int FramesToDraw = 120;

    /// <summary>Work the picture waits for, such as an extraction run for <c>--extract</c>.</summary>
    private static readonly List<Task> Holds = [];

    /// <summary>The picture is taken only once this work has finished (or failed).</summary>
    public static void Hold(Task work) => Holds.Add(work);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    private static readonly IntPtr HwndBottom = new(1);
    private const uint NoSize = 0x0001, NoMove = 0x0002, NoActivate = 0x0010;

    /// <summary>Takes the window's picture after it has drawn, then exits.</summary>
    public static void Prepare(Window window, string path, int width, int height, double? scale, bool report = false)
    {
        window.ShowActivated = report;
        window.Topmost = false;
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.WindowState = WindowState.Normal;
        window.Left = 40;
        window.Top = 40;
        window.Width = Math.Max(window.MinWidth, width);
        window.Height = Math.Max(window.MinHeight, height);
        if (!report) window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            SetWindowPos(hwnd, HwndBottom, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
        };

        var frames = 0;
        var done = false;
        void Capture()
        {
            if (done) return;
            done = true;
            CompositionTarget.Rendering -= OnFrame;
            try
            {
                if (report) AccessibilityReport.Write(window, path);
                else Save(window, path, scale);
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.GetFullPath(path) + ".error.txt", ex.ToString());
            }
            finally
            {
                Application.Current.Shutdown(0);
            }
        }

        void OnFrame(object? sender, EventArgs e)
        {
            frames++;
            if (frames != FramesToDraw) return;
            if (Holds.All(h => h.IsCompleted)) window.Dispatcher.BeginInvoke(new Action(Capture), DispatcherPriority.ApplicationIdle);
            else Task.WhenAll(Holds).ContinueWith(_ => window.Dispatcher.BeginInvoke(new Action(Capture), DispatcherPriority.ApplicationIdle));
        }

        window.ContentRendered += (_, _) =>
        {
            CompositionTarget.Rendering += OnFrame;
            // A covered window may draw slowly; never wait for ever.
            var fallback = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            fallback.Tick += (_, _) => { fallback.Stop(); Capture(); };
            fallback.Start();
        };
    }

    private static void Save(Window window, string path, double? scale)
    {
        if (window.Content is not FrameworkElement root) return;
        var dpi = VisualTreeHelper.GetDpi(window);
        double sx = scale ?? dpi.DpiScaleX, sy = scale ?? dpi.DpiScaleY;
        // The content as drawn: a dialog's content carries the zoom as its layout transform (Zoom.Prepare).
        var drawn = root.LayoutTransform.TransformBounds(new Rect(root.RenderSize));
        var width = (int)Math.Ceiling(drawn.Width * sx);
        var height = (int)Math.Ceiling(drawn.Height * sy);
        var bitmap = new RenderTargetBitmap(width, height, 96 * sx, 96 * sy, PixelFormats.Pbgra32);
        bitmap.Render(root);
        // A right-to-left root is drawn with its mirroring transform, so the picture comes out back to front; flip it
        // back to what the window shows.
        BitmapSource picture = root.FlowDirection == FlowDirection.RightToLeft
            ? new TransformedBitmap(bitmap, new ScaleTransform(-1, 1))
            : bitmap;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        using var stream = File.Create(full);
        encoder.Save(stream);
    }
}
