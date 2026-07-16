using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace ClaudeGameAssist;

/// <summary>
/// Captures what is on screen (the game) with GDI. The process is PerMonitorV2
/// DPI-aware, so all coordinates here are physical pixels.
/// </summary>
public static class ScreenshotService
{
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    /// <summary>
    /// Captures the given window's rect (usually the game that was in the foreground),
    /// falling back to the whole virtual screen. Returns the saved PNG path, or null.
    /// </summary>
    public static string? Capture(IntPtr preferredWindow)
    {
        try
        {
            int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);

            int x = vx, y = vy, w = vw, h = vh;

            if (preferredWindow != IntPtr.Zero && IsWindowVisible(preferredWindow) &&
                GetWindowRect(preferredWindow, out var r))
            {
                int rw = r.Right - r.Left, rh = r.Bottom - r.Top;
                if (rw >= 300 && rh >= 200)
                {
                    x = Math.Max(r.Left, vx);
                    y = Math.Max(r.Top, vy);
                    w = Math.Min(r.Right, vx + vw) - x;
                    h = Math.Min(r.Bottom, vy + vh) - y;
                }
            }
            if (w <= 0 || h <= 0) { x = vx; y = vy; w = vw; h = vh; }
            if (w <= 0 || h <= 0) return null;

            using var bmp = new Bitmap(w, h);
            using (var g = Graphics.FromImage(bmp))
                g.CopyFromScreen(x, y, 0, 0, new Size(w, h));

            // Keep token usage sane on big desktop monitors.
            Bitmap final = bmp;
            Bitmap? scaled = null;
            if (w > 1920)
            {
                int nw = 1920;
                int nh = Math.Max(1, (int)Math.Round(h * (1920.0 / w)));
                scaled = new Bitmap(bmp, nw, nh);
                final = scaled;
            }

            Storage.EnsureDirs();
            string path = Path.Combine(Storage.ScreenshotDir, $"shot_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
            final.Save(path, ImageFormat.Png);
            scaled?.Dispose();
            Storage.PruneScreenshots();
            return path;
        }
        catch
        {
            return null;
        }
    }
}
