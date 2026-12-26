using System;
using System.IO;

namespace IcsSchemaCompare.Core;

public static class AppPaths
{
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IcsSchemaCompare");
    public static string LogDirectory => Path.Combine(Root, "logs");
    public static string UndoDirectory => Path.Combine(Root, "undo");
    public static string SettingsDirectory => Path.Combine(Root, "settings");

    public static void EnsureAll()
    {
        Directory.CreateDirectory(LogDirectory);
        Directory.CreateDirectory(UndoDirectory);
        Directory.CreateDirectory(SettingsDirectory);
    }
}

public static class AppLog
{
    private static readonly object Gate = new();

    public static string CurrentFile =>
        Path.Combine(AppPaths.LogDirectory, "app-" + DateTime.Now.ToString("yyyyMMdd") + ".log");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex == null ? message : message + " :: " + ex.GetType().Name + ": " + ex.Message);

    public static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                AppPaths.EnsureAll();
                var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + level + "] " + message + Environment.NewLine;
                File.AppendAllText(CurrentFile, line);
            }
        }
        catch
        {
            // logging must never break the app
        }
    }
}
