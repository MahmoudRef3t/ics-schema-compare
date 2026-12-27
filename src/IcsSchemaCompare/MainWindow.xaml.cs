using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using IcsSchemaCompare.Core;
using IcsSchemaCompare.Services;
using IcsSchemaCompare.ViewModels;
using IcsSchemaCompare.Views;

namespace IcsSchemaCompare;

public partial class MainWindow : Window
{
    public MainViewModel ViewModel { get; }

    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new MainViewModel();
        DataContext = ViewModel;
        ViewModel.ConnectionRequested += OnConnectionRequested;
        ViewModel.ScrollToObjectRequested += OnScrollToObject;
        ViewModel.ConfirmHandler = OnConfirm;
        ViewModel.MessageHandler = OnMessage;
        Loaded += (_, _) =>
        {
            AppLog.Info("Main window loaded, " + ActualWidth + "x" + ActualHeight);
            ThemeService.Apply(ViewModel.IsDark);
        };
        PreviewKeyDown += OnPreviewKeyDown;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    public void ScrollScriptToSelection()
    {
        if (ViewModel.SelectedRow == null) return;
        ScriptList.UpdateLayout();
        OnScrollToObject(ViewModel.SelectedRow.Key);
        ScriptList.UpdateLayout();
        OnScrollToObject(ViewModel.SelectedRow.Key);
    }

    private void OnScrollToObject(string objectKey)
    {
        var lines = ViewModel.ScriptLines;
        for (int i = 0; i < lines.Count; i++)
        {
            if (string.Equals(lines[i].ObjectKey, objectKey, StringComparison.OrdinalIgnoreCase))
            {
                ScriptList.ScrollIntoView(lines[i]);
                return;
            }
        }
    }

    private bool OnConfirm(string title, string message)
    {
        var dialog = new ConfirmWindow(title, message) { Owner = this };
        return dialog.ShowDialog() == true;
    }

    private void OnMessage(string title, string message)
    {
        ShowInlineError(message);
        var dialog = new ConfirmWindow(title, message, true) { Owner = this };
        dialog.ShowDialog();
    }

    public void ShowInlineError(string message)
    {
        AppLog.Warn("UI message: " + message);
        try
        {
            ViewModel.GetType().GetProperty("StatusText");
        }
        catch
        {
            // ignore
        }
    }

    private async void OnConnectionRequested(bool isSource)
    {
        var current = isSource ? ViewModel.SourceSettings : ViewModel.TargetSettings;
        var dialog = new ConnectionDialog(current, isSource, ConnectionStore.Load().ConnectTimeoutSeconds) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result == null) return;

        ViewModel.SetConnection(isSource, dialog.Result, null);
        AppLog.Info("Connection set (" + (isSource ? "source" : "target") + "): " + dialog.Result.Caption);

        var settings = dialog.Result;
        try
        {
            var reader = new SchemaReader();
            var snapshot = await Task.Run(() => reader.ReadAsync(settings, null, CancellationToken.None));
            ViewModel.SetSnapshot(isSource, snapshot);
        }
        catch (Exception ex)
        {
            AppLog.Error("Reading schema after connect failed", ex);
            OnMessage(ViewModel.Strings.ErrorText, SqlErrorText.Describe(ex, ViewModel.Strings.IsArabic));
        }
    }

    private void Options_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OptionsWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var settings = ConnectionStore.Load();
        ThemeService.Apply(settings.DarkMode);
        ViewModel.IsDark = settings.DarkMode;
        ViewModel.ShowIdentical = settings.ShowIdentical;
        ViewModel.ApplyLanguage(settings.Arabic);
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        new AboutWindow { Owner = this }.ShowDialog();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // keep the maximized window inside the work area (custom chrome)
    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0024)
        {
            WmGetMinMaxInfo(hwnd, lParam);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private static void WmGetMinMaxInfo(IntPtr hwnd, IntPtr lParam)
    {
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        var monitor = MonitorFromWindow(hwnd, 2);
        if (monitor != IntPtr.Zero)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var work = info.rcWork;
                var full = info.rcMonitor;
                mmi.ptMaxPosition.x = Math.Abs(work.left - full.left);
                mmi.ptMaxPosition.y = Math.Abs(work.top - full.top);
                mmi.ptMaxSize.x = Math.Abs(work.right - work.left);
                mmi.ptMaxSize.y = Math.Abs(work.bottom - work.top);
                mmi.ptMaxTrackSize.x = mmi.ptMaxSize.x;
                mmi.ptMaxTrackSize.y = mmi.ptMaxSize.y;
            }
        }
        Marshal.StructureToPtr(mmi, lParam, true);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr handle, int flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }
}
