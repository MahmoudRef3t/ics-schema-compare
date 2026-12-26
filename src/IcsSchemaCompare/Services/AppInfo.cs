using System;
using System.Diagnostics;
using System.Reflection;

namespace IcsSchemaCompare.Services;

public static class AppInfo
{
    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? "1.0.0" : v.ToString(3);
        }
    }

    public static string BuildDate
    {
        get
        {
            try
            {
                var path = System.IO.Path.Combine(AppContext.BaseDirectory, "IcsSchemaCompare.dll");
                return System.IO.File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm");
            }
            catch
            {
                return "";
            }
        }
    }

    public static string VersionLine => "v" + Version + "  ·  " + BuildDate;
}
