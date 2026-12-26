using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using IcsSchemaCompare.Core;
using IcsSchemaCompare.Localization;
using IcsSchemaCompare.Services;

namespace IcsSchemaCompare.Views;

public partial class ConnectionDialog : Window
{
    private readonly SchemaReader _reader = new();
    private readonly Strings _strings = new();

    public ConnectionSettings? Result { get; private set; }

    public ConnectionDialog(ConnectionSettings? current)
    {
        InitializeComponent();
        var saved = ConnectionStore.Load();
        _strings.SetArabic(saved.Arabic);
        DataContext = new { Strings = _strings };

        if (current != null && !current.IsEmpty)
        {
            ServerBox.Text = current.Server;
            DatabaseBox.Text = current.Database;
            WindowsAuth.IsChecked = current.IntegratedSecurity;
            SqlAuth.IsChecked = !current.IntegratedSecurity;
            UserBox.Text = current.UserName;
            if (!string.IsNullOrEmpty(current.Password)) PasswordBox.Password = current.Password;
        }
        else if (saved.LastSource != null)
        {
            ServerBox.Text = saved.LastSource.Server;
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

    private void Input_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        MessageText.Text = "";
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
            TrustServerCertificate = true
        };
    }

    private async void LoadDatabases_Click(object sender, RoutedEventArgs e)
    {
        var settings = Build();
        if (string.IsNullOrWhiteSpace(settings.Server))
        {
            MessageText.Text = _strings.ServerText + " ?";
            return;
        }
        MessageText.Text = _strings.BusyText;
        try
        {
            var list = await Task.Run(() => _reader.ListDatabasesAsync(settings, CancellationToken.None));
            DatabaseBox.ItemsSource = list;
            if (list.Count > 0 && string.IsNullOrWhiteSpace(DatabaseBox.Text)) DatabaseBox.Text = list[0];
            MessageText.Text = list.Count + " database";
        }
        catch (Exception ex)
        {
            MessageText.Text = ex.Message;
            AppLog.Error("Listing databases failed", ex);
        }
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        var settings = Build();
        MessageText.Text = _strings.BusyText;
        try
        {
            var version = await Task.Run(() => _reader.TestAsync(settings, CancellationToken.None));
            MessageText.Text = "OK · " + version;
        }
        catch (Exception ex)
        {
            MessageText.Text = ex.Message;
            AppLog.Error("Connection test failed", ex);
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var settings = Build();
        if (string.IsNullOrWhiteSpace(settings.Server) || string.IsNullOrWhiteSpace(settings.Database))
        {
            MessageText.Text = _strings.NoConnectionTitle;
            return;
        }
        Result = settings;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
