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

        try
        {
            var saved = ConnectionStore.Load();
            _strings.SetArabic(saved.Arabic);
            DataContext = new { Strings = _strings };
            FlowDirection = _strings.IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            SetText(TitleText, _strings.IsArabic
                ? (isSource ? "اتصال المصدر" : "اتصال الهدف")
                : (isSource ? "Source connection" : "Target connection"));

            var remembered = isSource ? saved.LastSource : saved.LastTarget;
            var rememberedSettings = remembered == null ? null : ConnectionStore.FromDto(remembered);
            var prefill = ConnectionPrefill.Choose(current, rememberedSettings);
            ApplyPrefill(prefill);
            if (!string.IsNullOrWhiteSpace(prefill.Database) && string.IsNullOrWhiteSpace(prefill.Server))
            {
                SafeMessage(_strings.IsArabic
                    ? "آخر اتصال محفوظ كان ناقص اسم السيرفر. اكتب اسم السيرفر ثم اضغط «اختر قاعدة البيانات»."
                    : "The saved connection had no server name. Enter the server, then press Choose database.");
            }
        }
        catch (Exception ex)
        {
            // a bad saved record must never stop the dialog from opening
            AppLog.Error("Connection dialog could not prefill", ex);
            SafeMessage(_strings.IsArabic
                ? "تعذر قراءة آخر اتصال محفوظ، املأ البيانات من جديد."
                : "The last saved connection could not be read. Fill the fields again.");
        }

        Auth_Changed(null, null);
        Loaded += (_, _) => { if (ServerBox != null) ServerBox.Focus(); };
    }

    /// <summary>Applies a normalized connection to the controls that actually exist.</summary>
    private void ApplyPrefill(ConnectionSettings prefill)
    {
        if (prefill == null || prefill.IsEmpty) return;
        SetText(ServerBox, prefill.Server);
        SetText(DatabaseBox, prefill.Database);
        if (prefill.IntegratedSecurity)
        {
            SetChecked(WindowsAuth, true);
            SetChecked(SqlAuth, false);
            SetText(UserBox, "");
            if (PasswordBox != null) PasswordBox.Password = "";
        }
        else
        {
            SetChecked(WindowsAuth, false);
            SetChecked(SqlAuth, true);
            SetText(UserBox, prefill.UserName);
            if (PasswordBox != null) PasswordBox.Password = prefill.Password ?? "";
        }
    }

    private static void SetText(TextBox? box, string? value)
    {
        if (box != null) box.Text = value ?? "";
    }

    private static void SetText(ComboBox? box, string? value)
    {
        if (box != null) box.Text = value ?? "";
    }

    private static void SetText(TextBlock? block, string? value)
    {
        if (block != null) block.Text = value ?? "";
    }

    private static void SetChecked(RadioButton? radio, bool value)
    {
        if (radio != null) radio.IsChecked = value;
    }

    private static void SetEnabled(UIElement? element, bool value)
    {
        if (element != null) element.IsEnabled = value;
    }

    private void SafeMessage(string message)
    {
        try
        {
            if (MessageText == null) return;
            MessageText.Foreground = (System.Windows.Media.Brush)FindResource("RedBrush");
            MessageText.Text = message;
        }
        catch (Exception ex)
        {
            AppLog.Error("Showing a connection message failed", ex);
        }
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Auth_Changed(object? sender, RoutedEventArgs? e)
    {
        var sql = SqlAuth != null && SqlAuth.IsChecked == true;
        SetEnabled(UserBox, sql);
        SetEnabled(PasswordBox, sql);
        if (UserBox != null) UserBox.Opacity = sql ? 1 : 0.5;
        if (PasswordBox != null) PasswordBox.Opacity = sql ? 1 : 0.5;
    }

    private void Input_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_working && MessageText != null) MessageText.Text = "";
    }

    private ConnectionSettings Build()
    {
        return new ConnectionSettings
        {
            Server = (ServerBox?.Text ?? "").Trim(),
            Database = (DatabaseBox?.Text ?? "").Trim(),
            IntegratedSecurity = WindowsAuth != null && WindowsAuth.IsChecked == true,
            UserName = (UserBox?.Text ?? "").Trim(),
            Password = PasswordBox?.Password ?? "",
            Encrypt = false,
            TrustServerCertificate = true,
            ConnectTimeoutSeconds = _timeoutSeconds
        }.Normalize();
    }

    private void SetWorking(bool working, string message, bool isError = false)
    {
        _working = working;
        try
        {
            if (MessageText != null)
            {
                MessageText.Foreground = (System.Windows.Media.Brush)FindResource(isError ? "RedBrush" : "TextSecondary");
                MessageText.Text = message;
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Showing a connection message failed", ex);
        }
        SetEnabled(TestButton, !working);
        SetEnabled(LoadDbButton, !working);
        SetEnabled(OkButton, !working);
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
                    : "No answer within " + (int)deadline.TotalSeconds + " seconds. Check the server name and network.", true);
                return;
            }
            var text = await call;
            SetWorking(false, text + " · " + ((int)(DateTime.UtcNow - started).TotalMilliseconds) + " ms");
        }
        catch (Exception ex)
        {
            AppLog.Error("Connection operation failed", ex);
            SetWorking(false, SqlErrorText.Describe(ex, _strings.IsArabic), true);
        }
    }

    private async void LoadDatabases_Click(object sender, RoutedEventArgs e)
    {
        var settings = Build();
        if (string.IsNullOrWhiteSpace(settings.Server))
        {
            SetWorking(false, _strings.IsArabic ? "اكتب اسم السيرفر الأول." : "Enter the server name first.", true);
            return;
        }
        string? first = null;
        await RunAsync(async (cs, ct) =>
        {
            var list = await _reader.ListDatabasesAsync(cs, ct);
            if (DatabaseBox != null) DatabaseBox.ItemsSource = list;
            if (list.Count > 0) first = list[0];
            return _strings.IsArabic ? list.Count + " قاعدة بيانات على السيرفر" : list.Count + " databases on the server";
        }, settings, _strings.BusyText);
        if (!_working && first != null && DatabaseBox != null && string.IsNullOrWhiteSpace(DatabaseBox.Text)) DatabaseBox.Text = first;
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        var settings = Build();
        if (string.IsNullOrWhiteSpace(settings.Server))
        {
            SetWorking(false, _strings.IsArabic ? "اكتب اسم السيرفر الأول." : "Enter the server name first.", true);
            return;
        }
        await RunAsync(async (cs, ct) => "OK · " + await _reader.TestAsync(cs, ct), settings, _strings.BusyText);
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var settings = Build();
        if (string.IsNullOrWhiteSpace(settings.Server) || string.IsNullOrWhiteSpace(settings.Database))
        {
            SetWorking(false, _strings.IsArabic ? "السيرفر وقاعدة البيانات مطلوبين." : "Server and database are required.", true);
            return;
        }
        if (SaveCheck?.IsChecked == true)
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

    /// <summary>Used by the in-app self test: what the dialog actually shows right now.</summary>
    public string SelfTestState() =>
        (ServerBox?.Text ?? "") + "|" + (DatabaseBox?.Text ?? "") + "|" + (UserBox?.Text ?? "") + "|" +
        (WindowsAuth?.IsChecked == true ? "win" : "sql") + "|" + (PasswordBox?.Password?.Length ?? 0) + "|" +
        (MessageText?.Text ?? "");

    /// <summary>Used by the in-app self test: press the choose-database button.</summary>
    public void SelfTestChooseDatabase() => LoadDatabases_Click(this, new RoutedEventArgs());
}
