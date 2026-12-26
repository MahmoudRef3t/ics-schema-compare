using System;
using System.Windows;

namespace IcsSchemaCompare.Services;

public static class ThemeService
{
    public static bool IsDark { get; private set; }

    public static void Apply(bool dark)
    {
        var app = Application.Current;
        if (app == null) return;
        var dicts = app.Resources.MergedDictionaries;
        var source = new Uri(dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative);
        for (int i = 0; i < dicts.Count; i++)
        {
            var existing = dicts[i].Source?.OriginalString ?? "";
            if (existing.Contains("Themes/Light.xaml") || existing.Contains("Themes/Dark.xaml"))
            {
                dicts[i] = new ResourceDictionary { Source = source };
                IsDark = dark;
                return;
            }
        }
        dicts.Insert(0, new ResourceDictionary { Source = source });
        IsDark = dark;
    }
}
