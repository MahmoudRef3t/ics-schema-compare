using System;
using System.Windows;
using System.Windows.Input;
using IcsSchemaCompare.Core;
using IcsSchemaCompare.Localization;
using IcsSchemaCompare.Services;

namespace IcsSchemaCompare.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        var strings = new Strings();
        var settings = ConnectionStore.Load();
        strings.SetArabic(settings.Arabic);
        FlowDirection = strings.IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        TitleText.Text = strings.IsArabic ? "عن البرنامج" : "About";
        OkButton.Content = strings.OkButtonText;
        VersionText.Text = "v" + AppInfo.Version + "  ·  " + AppInfo.BuildDate;
        DescriptionText.Text = strings.IsArabic
            ? "بيقارن ديزاين (schema) قاعدتي SQL Server ويطبق الاختلافات. مقارنة ديزاين بس — مفيش مقارنة داتا. بيشتغل مع SQL Server 2008 وأحدث."
            : "Compares the schema of two SQL Server databases and applies the differences. Schema only, no data compare. Works with SQL Server 2008 and newer.";
        RuntimeText.Text = ".NET " + Environment.Version + "  ·  " + (Environment.Is64BitProcess ? "x64" : "x86");
        SqlText.Text = "SQL Server 2008+  ·  compatibility level 100+";
        PathsText.Text = AppPaths.Root;
        LogText.Text = (strings.IsArabic
            ? "ملف اللوج: " + AppPaths.LogDirectory + " — بيسجل كل خطوة، أي خطأ بالتفاصيل الكاملة، ومسار سكربت الـ undo. ابعت الملف ده لو حصلت مشكلة."
            : "Log file: " + AppPaths.LogDirectory + " - records every step, every failure with full detail, and the undo script path. Send that file if something goes wrong.");
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
