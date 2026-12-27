using System;
using System.Windows;
using System.Windows.Input;
using IcsSchemaCompare.Core;
using IcsSchemaCompare.Localization;
using IcsSchemaCompare.Services;

namespace IcsSchemaCompare.Views;

public partial class OptionsWindow : Window
{
    private readonly Strings _strings = new();
    private readonly AppSettingsDto _settings;

    public OptionsWindow()
    {
        InitializeComponent();
        _settings = ConnectionStore.Load();
        _strings.SetArabic(_settings.Arabic);

        TitleText.Text = _strings.IsArabic ? "الإعدادات" : "Options";
        ThemeLabel.Text = _strings.IsArabic ? "المظهر" : "Theme";
        LightRadio.Content = _strings.DayText;
        DarkRadio.Content = _strings.NightText;
        LanguageLabel.Text = _strings.IsArabic ? "اللغة" : "Language";
        TimeoutLabel.Text = _strings.IsArabic ? "مهلة الاتصال (ثانية)" : "Connect timeout (seconds)";
        ShowSameCheck.Content = _strings.ShowSameText;
        PathsLabel.Text = _strings.IsArabic ? "مسارات الملفات" : "File locations";
        OkButton.Content = _strings.OkButtonText;
        CancelButton.Content = _strings.CancelButtonText;

        LightRadio.IsChecked = !_settings.DarkMode;
        DarkRadio.IsChecked = _settings.DarkMode;
        ArabicRadio.IsChecked = _settings.Arabic;
        EnglishRadio.IsChecked = !_settings.Arabic;
        ShowSameCheck.IsChecked = _settings.ShowIdentical;
        TimeoutBox.Text = _settings.ConnectTimeoutSeconds.ToString();
        LogPathText.Text = "logs: " + AppPaths.LogDirectory;
        UndoPathText.Text = "undo: " + AppPaths.UndoDirectory;
    }

    public bool ThemeChanged { get; private set; }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(TimeoutBox.Text.Trim(), out var timeout) && timeout >= 5 && timeout <= 300)
            _settings.ConnectTimeoutSeconds = timeout;
        _settings.DarkMode = DarkRadio.IsChecked == true;
        _settings.Arabic = ArabicRadio.IsChecked == true;
        _settings.ShowIdentical = ShowSameCheck.IsChecked == true;
        ConnectionStore.Save(_settings);
        ThemeChanged = true;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
