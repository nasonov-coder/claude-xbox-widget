using System.Threading;
using System.Windows;

namespace ClaudeGameAssist;

public partial class App : Application
{
    private Mutex? _mutex;
    private EventWaitHandle? _showSignal;
    private System.Windows.Forms.NotifyIcon? _tray;
    private MainWindow? _window;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, @"Local\ClaudeGameAssist.Single", out bool isFirstInstance);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ClaudeGameAssist.Show");
        if (!isFirstInstance)
        {
            // Another instance is running: ask it to show itself, then leave.
            _showSignal.Set();
            Shutdown();
            return;
        }

        Storage.EnsureDirs();

        _window = new MainWindow();
        _window.InitializeHiddenHandle();

        SetupTray();

        var signalWatcher = new Thread(() =>
        {
            while (true)
            {
                try { _showSignal.WaitOne(); } catch { return; }
                Dispatcher.InvokeAsync(() => _window?.ShowOverlay(false));
            }
        })
        { IsBackground = true };
        signalWatcher.Start();

        _window.ShowOverlay(false);
    }

    private void SetupTray()
    {
        _tray = new System.Windows.Forms.NotifyIcon
        {
            Text = "Claude Game Assist",
            Icon = CreateTrayIcon(),
            Visible = true,
        };

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Open", null, (s, a) => Dispatcher.InvokeAsync(() => _window?.ShowOverlay(true)));
        menu.Items.Add("Settings", null, (s, a) => Dispatcher.InvokeAsync(() => _window?.ShowOverlaySettings()));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Quit", null, (s, a) => Dispatcher.InvokeAsync(QuitApp));
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (s, a) => Dispatcher.InvokeAsync(() => _window?.ToggleOverlay());
    }

    private static System.Drawing.Icon CreateTrayIcon()
    {
        using var bmp = new System.Drawing.Bitmap(32, 32);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(System.Drawing.Color.Transparent);
            using var brush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(16, 124, 16));
            g.FillEllipse(brush, 1, 1, 30, 30);
            using var font = new System.Drawing.Font("Segoe UI", 16, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
            using var sf = new System.Drawing.StringFormat
            {
                Alignment = System.Drawing.StringAlignment.Center,
                LineAlignment = System.Drawing.StringAlignment.Center,
            };
            g.DrawString("C", font, System.Drawing.Brushes.White, new System.Drawing.RectangleF(0, 1, 32, 32), sf);
        }
        return System.Drawing.Icon.FromHandle(bmp.GetHicon());
    }

    public void QuitApp()
    {
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _tray = null;
        }
        _window?.ForceClose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        base.OnExit(e);
    }
}
