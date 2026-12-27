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
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Unobserved background exception", args.Exception);
            args.SetObserved();
            ReportCalm(args.Exception);
        };

        var args = e.Args ?? Array.Empty<string>();
        DemoMode = HasFlag(args, "--demo");
        AppLog.Info("Startup: " + string.Join(" ", args) + " | version " + AppInfo.Version);

        var settings = ConnectionStore.Load();
        ThemeService.Apply(settings.DarkMode);

        if (HasFlag(args, "--selftest-dialog"))
        {
            var failures = RunDialogSelfTest();
            Current.Shutdown(failures == 0 ? 0 : 1);
            return;
        }

        if (HasFlag(args, "--smoke") || HasFlag(args, "--shot") || HasFlag(args, "--selftest-dialog"))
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

        var stateIndex = IndexOfFlag(args, "--state");
        var state = stateIndex >= 0 && stateIndex + 1 < args.Length ? args[stateIndex + 1] : "";
        var running = string.Equals(state, "running", StringComparison.OrdinalIgnoreCase);

        if (DemoMode && running) window.ViewModel.LoadDemoInProgress();
        else if (DemoMode) window.ViewModel.LoadDemo();
        else if (running) window.ViewModel.ApplyBusyState(window.ViewModel.Strings.ReadingText);
        if (HasFlag(args, "--report-failure"))
            window.ViewModel.LoadDemoReport(true);
        else if (HasFlag(args, "--report-ok"))
            window.ViewModel.LoadDemoReport(false);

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

        var langIndex = IndexOfFlag(args, "--lang");
        if (langIndex >= 0 && langIndex + 1 < args.Length)
            window.ViewModel.ApplyLanguage(!string.Equals(args[langIndex + 1], "en", StringComparison.OrdinalIgnoreCase));

        var searchIndex = IndexOfFlag(args, "--search");
        if (searchIndex >= 0 && searchIndex + 1 < args.Length)
            window.ViewModel.SearchText = args[searchIndex + 1];

        if (HasFlag(args, "--show-same"))
            window.ViewModel.ShowIdentical = true;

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

            AppLog.Info("Capture: start, window content " + (window.Content?.GetType().Name ?? "null"));
            var root = window.Content as FrameworkElement;
            var background = Application.Current.TryFindResource("WindowBg") as Brush ?? Brushes.White;
            var canvas = new Grid { Width = width, Height = height, Background = background };

            if (root != null)
            {
                // detaching drops the DataContext the window was supplying, so hand it over explicitly
                window.Content = null;
                canvas.DataContext = window.DataContext;
                root.DataContext = window.DataContext;
                canvas.Children.Add(root);
            }

            var all = Environment.GetCommandLineArgs();
            var screenIndex = IndexOfFlag(all, "--screen");
            var screen = screenIndex >= 0 && screenIndex + 1 < all.Length ? all[screenIndex + 1] : "";

            Window? dialog = screen switch
            {
                "options" => new Views.OptionsWindow(),
                "about" => new Views.AboutWindow(),
                "connection" => new Views.ConnectionDialog(null),
                _ => null
            };

            if (dialog != null)
            {
                dialog.UpdateLayout();
                var dlgRoot = dialog.Content as FrameworkElement;
                dialog.Content = null;
                if (dlgRoot != null)
                {
                    dlgRoot.Width = dialog.Width;
                    dlgRoot.Height = dialog.Height;
                    dlgRoot.DataContext = dialog.DataContext;
                    dlgRoot.HorizontalAlignment = HorizontalAlignment.Center;
                    dlgRoot.VerticalAlignment = VerticalAlignment.Center;
                    var scrim = new Border { Background = new SolidColorBrush(Color.FromArgb(96, 12, 16, 24)) };
                    canvas.Children.Add(scrim);
                    canvas.Children.Add(dlgRoot);
                }
            }

            AppLog.Info("Capture: detached, children " + canvas.Children.Count);
            canvas.Measure(new Size(width, height));
            canvas.Arrange(new Rect(0, 0, width, height));
            canvas.UpdateLayout();
            (window as MainWindow)?.ScrollScriptToSelection();
            canvas.UpdateLayout();

            AppLog.Info("Capture: laid out, rendering");
            var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(canvas);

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

    /// <summary>
    /// Opens the connection dialog against every shape of saved record we can meet,
    /// including a Windows-auth one and a legacy half-empty one, and reports any failure.
    /// </summary>
    private static int RunDialogSelfTest()
    {
        var path = Path.Combine(AppPaths.SettingsDirectory, "settings.json");
        var backup = File.Exists(path) ? File.ReadAllText(path) : null;
        var failures = 0;

        void Check(string name, Action action)
        {
            try
            {
                action();
                AppLog.Info("SELFTEST PASS: " + name);
            }
            catch (Exception ex)
            {
                failures++;
                AppLog.Error("SELFTEST FAIL: " + name, ex);
            }
        }

        var shapes = new (string Name, string Json)[]
        {
            ("remembered windows auth", "{\"Arabic\":true,\"LastSource\":{\"Server\":\"SRV-SQL01\\\\ICS\",\"Database\":\"ACCOUNT\",\"Integrated\":true,\"User\":\"\",\"EncryptedPassword\":\"\"}}"),
            ("remembered sql auth", "{\"Arabic\":false,\"LastSource\":{\"Server\":\"10.0.0.9,1433\",\"Database\":\"ACCOUNT\",\"Integrated\":false,\"User\":\"sa\",\"EncryptedPassword\":\"\"}}"),
            ("legacy record with missing fields", "{\"LastSource\":{\"Server\":null,\"Database\":null,\"Integrated\":false,\"User\":null,\"EncryptedPassword\":null}}"),
            ("empty settings file", "{}")
        };

        try
        {
            foreach (var shape in shapes)
            {
                Directory.CreateDirectory(AppPaths.SettingsDirectory);
                File.WriteAllText(path, shape.Json);
                Check(shape.Name, () =>
                {
                    var dialog = new Views.ConnectionDialog(null, true, 20);
                    dialog.UpdateLayout();
                    var target = new Views.ConnectionDialog(new Core.ConnectionSettings { Server = "NOW", Database = "D1" }, false, 20);
                    target.UpdateLayout();
                });
            }
            Check("saved record keeps every field", () =>
            {
                var full = new Core.ConnectionSettings
                {
                    Server = "SRV-SQL01\\ICS",
                    Database = "ACCOUNT_KSA",
                    IntegratedSecurity = false,
                    UserName = "sa",
                    Password = "P@ssw0rd",
                    ConnectTimeoutSeconds = 25
                };
                var saved = ConnectionStore.Load();
                saved.LastTarget = ConnectionStore.ToDto(full);
                ConnectionStore.Save(saved);

                var back = ConnectionStore.FromDto(ConnectionStore.Load().LastTarget!);
                if (back.Server != full.Server) throw new Exception("server did not round trip: '" + back.Server + "'");
                if (back.Database != full.Database) throw new Exception("database did not round trip: '" + back.Database + "'");
                if (back.UserName != full.UserName) throw new Exception("user did not round trip: '" + back.UserName + "'");
                if (back.Password != full.Password) throw new Exception("password did not round trip");
                if (back.IntegratedSecurity) throw new Exception("auth type did not round trip");

                var dialog = new Views.ConnectionDialog(null, false, 25);
                dialog.UpdateLayout();
                var state = dialog.SelfTestState();
                AppLog.Info("SELFTEST dialog state: " + state);
                if (!state.StartsWith("SRV-SQL01\\ICS|ACCOUNT_KSA|sa|sql|8|"))
                    throw new Exception("the dialog did not restore every field: " + state);
            });

            Check("choose database with an empty server says so", () =>
            {
                if (File.Exists(path)) File.Delete(path);
                var dialog = new Views.ConnectionDialog(null, true, 20);
                dialog.UpdateLayout();
                dialog.SelfTestChooseDatabase();
                var state = dialog.SelfTestState();
                AppLog.Info("SELFTEST empty server state: " + state);
                if (!state.Contains("السيرفر")) throw new Exception("no message about the missing server: " + state);
            });

            Check("dialog from a fresh install", () =>
            {
                if (File.Exists(path)) File.Delete(path);
                var dialog = new Views.ConnectionDialog(null, false, 20);
                dialog.UpdateLayout();
            });
        }
        finally
        {
            try
            {
                if (backup != null) File.WriteAllText(path, backup);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                AppLog.Error("Restoring settings after the self test failed", ex);
            }
        }

        AppLog.Info("Dialog self test finished, failures: " + failures);
        return failures;
    }

    private static void StartWatchdog()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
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
        ReportCalm(e.Exception);
    }

    /// <summary>One calm message for any failure, never a .NET exception dialog.</summary>
    private void ReportCalm(Exception? ex)
    {
        if (ex == null) return;
        var win = MainWindow as MainWindow;
        if (win == null || !win.IsLoaded) return;
        try
        {
            var arabic = win.ViewModel.Strings.IsArabic;
            var head = arabic ? "حصلت مشكلة غير متوقعة، لكن البرنامج شغال." : "Something went wrong, but the app is still running.";
            var detail = SqlErrorText.Describe(ex, arabic);
            win.ShowInlineError(head + " " + (arabic ? "التفاصيل في ملف اللوج." : "Details are in the log file."));
            AppLog.Error("Reported to the user: " + head);
            _ = detail;
        }
        catch (Exception inner)
        {
            AppLog.Error("Showing the calm error failed", inner);
        }
    }
}
