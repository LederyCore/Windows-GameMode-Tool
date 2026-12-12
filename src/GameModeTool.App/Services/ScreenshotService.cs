using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Media.Imaging;
using GameModeTool.App.Native;
using GameModeTool.Core.Models;
using WinForms = System.Windows.Forms;
using WpfClipboard = System.Windows.Clipboard;

namespace GameModeTool.App.Services;

public sealed class ScreenshotService
{
    public string Capture(RecordingOptions options)
    {
        var outputDir = string.IsNullOrWhiteSpace(options.ScreenshotsDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "GameModeHUD", "Screenshots")
            : options.ScreenshotsDirectory;

        Directory.CreateDirectory(outputDir);

        var bounds = ResolveCaptureBounds(options.ScreenshotMode);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            bounds = WinForms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        }

        var isJpg = string.Equals(options.ScreenshotFormat, "jpg", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(options.ScreenshotFormat, "jpeg", StringComparison.OrdinalIgnoreCase);

        var ext = isJpg ? "jpg" : "png";
        var fileName = $"Screenshot_{DateTime.Now:yyyyMMdd_HHmmss_fff}.{ext}";
        var fullPath = Path.Combine(outputDir, fileName);

        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
        }

        bitmap.Save(fullPath, isJpg ? ImageFormat.Jpeg : ImageFormat.Png);

        if (options.CopyScreenshotToClipboard)
        {
            TryCopyToClipboard(fullPath);
        }

        return fullPath;
    }

    private static Rectangle ResolveCaptureBounds(ScreenshotCaptureMode mode)
    {
        switch (mode)
        {
            case ScreenshotCaptureMode.AllMonitors:
                return WinForms.SystemInformation.VirtualScreen;

            case ScreenshotCaptureMode.ActiveWindow:
                var fg = Win32Interop.GetForegroundWindow();
                if (fg != IntPtr.Zero && Win32Interop.GetWindowRect(fg, out var rect) &&
                    rect.Width > 0 && rect.Height > 0)
                {
                    return new Rectangle(rect.Left, rect.Top, rect.Width, rect.Height);
                }
                return WinForms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);

            case ScreenshotCaptureMode.PrimaryMonitor:
            default:
                return WinForms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        }
    }

    private static void TryCopyToClipboard(string imagePath)
    {
        try
        {
            var uri = new Uri(imagePath, UriKind.Absolute);
            var bitmapImage = new BitmapImage();
            bitmapImage.BeginInit();
            bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
            bitmapImage.UriSource = uri;
            bitmapImage.EndInit();
            bitmapImage.Freeze();

            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                WpfClipboard.SetImage(bitmapImage);
            });
        }
        catch
        {
            // Clipboard may be locked by another application; file is still saved safely.
        }
    }
}
