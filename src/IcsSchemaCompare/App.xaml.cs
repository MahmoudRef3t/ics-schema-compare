using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IcsSchemaCompare.Core;
using IcsSchemaCompare.Services;
using IcsSchemaCompare.ViewModels;

namespace IcsSchemaCompare;

public partial class App : Application
{
    public static bool DemoMode { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppPaths.EnsureAll();
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error("Unhandled domain exception", args.ExceptionObject as Exception);

        var args = e.Args ?? Array.Empty<string>();
        DemoMode = HasFlag(args, "--demo");
        AppLog.Info("Startup: " + string.Join(" ", args) + " | version " + AppInfo.Version);

        var settings = ConnectionStore.Load();
        ThemeService.Apply(settings.DarkMode);

        if (HasFlag(args, "--smoke") || HasFlag(args, "--shot"))
            StartWatchdog();

        MainWindow window;
        try
        {
            window = new MainWindow();
        }
        catch (Exception ex)
        {
            AppLog.Error("Startup failed while creating the main window", ex);
            Shutdown(3);
            return;
        }
        MainWindow = window;

        if (DemoMode) window.ViewModel.LoadDemo();

        if (HasFlag(args, "--shot"))
        {
            // render off-screen at the agreed size so the capture is never clamped to the runner's screen
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = 0;
            window.Width = 1366;
            window.Height = 660;
            window.ShowInTaskbar = false;
            window.WindowState = WindowState.Normal;
        }

        if (HasFlag(args, "--dark"))
        {
            window.ViewModel.IsDark = true;
            ThemeService.Apply(true);
        }

        var tabIndex = IndexOfFlag(args, "--tab");
        if (tabIndex >= 0 && tabIndex + 1 < args.Length && int.TryParse(args[tabIndex + 1], out var tab))
            window.ViewModel.ActiveTab = tab;

        window.Show();

        AppLog.Info("Window shown: " + window.ActualWidth + "x" + window.ActualHeight);

        var shotIndex = IndexOfFlag(args, "--shot");
        if (shotIndex >= 0 && shotIndex + 1 < args.Length)
        {
            var path = args[shotIndex + 1];
            window.Dispatcher.BeginInvoke(new Action(() => CaptureAndExit(window, path)), DispatcherPriority.ApplicationIdle);
        }
        else if (HasFlag(args, "--smoke"))
        {
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                AppLog.Info("Smoke: window opened, size " + window.ActualWidth + "x" + window.ActualHeight);
                Shutdown(0);
            }), DispatcherPriority.ApplicationIdle);
        }
    }

    private static void CaptureAndExit(Window window, string path)
    {
        try
        {
            const int width = 1366;
            const int height = 660;
            window.UpdateLayout();

            // Render the window content as a standalone visual at the agreed size.
            // The runner's screen can be smaller than 1366 wide, and a window that the OS
            // clamped would clip the right-hand controls; a detached visual cannot be clamped.
            var root = window.Content as FrameworkElement;
            var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            if (root != null)
            {
                window.Content = null;
                var background = Application.Current.TryFindResource("WindowBg") as Brush ?? Brushes.White;
                var host = new Border
                {
                    Width = width,
                    Height = height,
                    Background = background,
                    DataContext = window.DataContext,
                    Child = root
                };
                host.Measure(new Size(width, height));
                host.Arrange(new Rect(0, 0, width, height));
                host.UpdateLayout();
                AppLog.Info("Capture: host " + host.ActualWidth + "x" + host.ActualHeight + " root " + root.ActualWidth + "x" + root.ActualHeight);
                bmp.Render(host);
            }
            else
            {
                bmp.Render(window);
            }

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var fs = File.Create(path)) encoder.Save(fs);
            AppLog.Info("Screenshot written: " + path + " (" + width + "x" + height + ")");
            Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            AppLog.Error("Screenshot failed", ex);
            Current.Shutdown(2);
        }
    }

    private static void StartWatchdog()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        timer.Tick += (_, _) =>
        {
            AppLog.Error("Watchdog: the app did not finish its headless run within 30s, exiting");
            timer.Stop();
            Current.Shutdown(4);
        };
        timer.Start();
    }

    private static bool HasFlag(string[] args, string flag)
    {
        foreach (var a in args)
            if (string.Equals(a, flag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static int IndexOfFlag(string[] args, string flag)
    {
        for (int i = 0; i < args.Length; i++)
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("Unhandled UI exception", e.Exception);
        e.Handled = true;
        var win = MainWindow as MainWindow;
        if (win == null || !win.IsLoaded)
        {
            // a startup failure must not leave a headless process hanging
            Current.Shutdown(5);
            return;
        }
        try
        {
            win.ShowInlineError(e.Exception.Message);
        }
        catch
        {
            // ignore
        }
    }
}
