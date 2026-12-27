using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using IcsSchemaCompare.Core;
using IcsSchemaCompare.Localization;
using IcsSchemaCompare.Services;

namespace IcsSchemaCompare.Views;

public partial class ConnectionDialog : Window
{
    private readonly SchemaReader _reader = new();
    private readonly Strings _strings = new();
    private readonly bool _isSource;
    private readonly int _timeoutSeconds;
    private CancellationTokenSource? _busy;
    private bool _working;

    public ConnectionSettings? Result { get; private set; }

    public ConnectionDialog(ConnectionSettings? current, bool isSource = true, int timeoutSeconds = 20)
    {
        InitializeComponent();
        _isSource = isSource;
        _timeoutSeconds = timeoutSeconds <= 0 ? 20 : timeoutSeconds;

        var saved = ConnectionStore.Load();
        _strings.SetArabic(saved.Arabic);
        DataContext = new { Strings = _strings };
        TitleText.Text = _strings.IsArabic
            ? (isSource ? "اتصال المصدر" : "اتصال الهدف")
            : (isSource ? "Source connection" : "Target connection");

        var remembered = isSource ? saved.LastSource : saved.LastTarget;
        var prefill = current != null && !current.IsEmpty ? current
                    : remembered != null ? ConnectionStore.FromDto(remembered)
                    : null;

        if (prefill != null)
        {
            ServerBox.Text = prefill.Server;
            DatabaseBox.Text = prefill.Database;
            WindowsAuth.IsChecked = prefill.IntegratedSecurity;
            SqlAuth.IsChecked = !prefill.IntegratedSecurity;
            UserBox.Text = prefill.UserName;
            if (!string.IsNullOrEmpty(prefill.Password)) PasswordBox.Password = prefill.Password;
        }

        Auth_Changed(null, null);
        Loaded += (_, _) => ServerBox.Focus();
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Auth_Changed(object? sender, RoutedEventArgs? e)
    {
        var sql = SqlAuth.IsChecked == true;
        UserBox.IsEnabled = sql;
        PasswordBox.IsEnabled = sql;
        UserBox.Opacity = sql ? 1 : 0.5;
        PasswordBox.Opacity = sql ? 1 : 0.5;
    }

    private void Input_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_working) MessageText.Text = "";
    }

    private ConnectionSettings Build()
    {
        return new ConnectionSettings
        {
            Server = ServerBox.Text.Trim(),
            Database = DatabaseBox.Text.Trim(),
            IntegratedSecurity = WindowsAuth.IsChecked == true,
            UserName = UserBox.Text.Trim(),
            Password = PasswordBox.Password,
            Encrypt = false,
            TrustServerCertificate = true,
            ConnectTimeoutSeconds = _timeoutSeconds
        };
    }

    private void SetWorking(bool working, string message)
    {
        _working = working;
        MessageText.Foreground = (System.Windows.Media.Brush)FindResource(working ? "TextSecondary" : "RedBrush");
        MessageText.Text = message;
        TestButton.IsEnabled = !working;
        LoadDbButton.IsEnabled = !working;
        OkButton.IsEnabled = !working;
    }

    /// <summary>Runs a server call with a hard deadline so the dialog can never wait forever.</summary>
    private async Task RunAsync(Func<ConnectionSettings, CancellationToken, Task<string>> work, ConnectionSettings settings, string busyText)
    {
        if (_working) return;
        _busy?.Cancel();
        _busy = new CancellationTokenSource();
        var ct = _busy.Token;
        var deadline = TimeSpan.FromSeconds(_timeoutSeconds + 20);
        SetWorking(true, busyText);
        var started = DateTime.UtcNow;
        try
        {
            var call = Task.Run(() => work(settings, ct), ct);
            var done = await Task.WhenAny(call, Task.Delay(deadline, ct));
            if (done != call)
            {
                SetWorking(false, _strings.IsArabic
                    ? "انتهت المهلة (" + (int)deadline.TotalSeconds + " ثانية) ولم يرد السيرفر. تأكد من الاسم والشبكة."
                    : "No answer within " + (int)deadline.TotalSeconds + " seconds. Check the server name and network.");
                return;
            }
            var text = await call;
            SetWorking(false, text + " · " + ((int)(DateTime.UtcNow - started).TotalMilliseconds) + " ms");
        }
        catch (Exception ex)
        {
            AppLog.Error("Connection operation failed", ex);
            SetWorking(false, SqlErrorText.Describe(ex, _strings.IsArabic));
        }
    }

    private async void LoadDatabases_Click(object sender, RoutedEventArgs e)
    {
        var settings = Build();
        if (string.IsNullOrWhiteSpace(settings.Server))
        {
            SetWorking(false, _strings.IsArabic ? "اكتب اسم السيرفر الأول." : "Enter the server name first.");
            return;
        }
        string? first = null;
        await RunAsync(async (cs, ct) =>
        {
            var list = await _reader.ListDatabasesAsync(cs, ct);
            DatabaseBox.ItemsSource = list;
            if (list.Count > 0) first = list[0];
            return _strings.IsArabic ? list.Count + " قاعدة بيانات على السيرفر" : list.Count + " databases on the server";
        }, settings, _strings.BusyText);
        if (!_working && first != null && string.IsNullOrWhiteSpace(DatabaseBox.Text)) DatabaseBox.Text = first;
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        var settings = Build();
        if (string.IsNullOrWhiteSpace(settings.Server))
        {
            SetWorking(false, _strings.IsArabic ? "اكتب اسم السيرفر الأول." : "Enter the server name first.");
            return;
        }
        await RunAsync(async (cs, ct) => "OK · " + await _reader.TestAsync(cs, ct), settings, _strings.BusyText);
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var settings = Build();
        if (string.IsNullOrWhiteSpace(settings.Server) || string.IsNullOrWhiteSpace(settings.Database))
        {
            SetWorking(false, _strings.IsArabic ? "السيرفر وقاعدة البيانات مطلوبين." : "Server and database are required.");
            return;
        }
        if (SaveCheck.IsChecked == true)
        {
            try
            {
                var saved = ConnectionStore.Load();
                if (_isSource) saved.LastSource = ConnectionStore.ToDto(settings);
                else saved.LastTarget = ConnectionStore.ToDto(settings);
                ConnectionStore.Save(saved);
            }
            catch (Exception ex)
            {
                AppLog.Error("Saving the last connection failed", ex);
            }
        }
        Result = settings;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
