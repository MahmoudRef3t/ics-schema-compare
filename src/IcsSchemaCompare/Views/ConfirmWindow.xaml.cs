using System.Windows;
using System.Windows.Input;
using IcsSchemaCompare.Localization;

namespace IcsSchemaCompare.Views;

public partial class ConfirmWindow : Window
{
    public ConfirmWindow(string title, string message, bool infoOnly = false)
    {
        InitializeComponent();
        var strings = new Strings();
        var settings = Services.ConnectionStore.Load();
        strings.SetArabic(settings.Arabic);
        TitleText.Text = title;
        MessageText.Text = message;
        OkButton.Content = strings.OkButtonText;
        CancelButton.Content = strings.CancelButtonText;
        if (infoOnly) CancelButton.Visibility = Visibility.Collapsed;
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
