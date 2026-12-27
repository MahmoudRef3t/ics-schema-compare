using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IcsSchemaCompare.Core;

namespace IcsSchemaCompare.Services;

public sealed class SavedConnectionDto
{
    public string Name { get; set; } = "";
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public bool Integrated { get; set; } = true;
    public string User { get; set; } = "";
    public string EncryptedPassword { get; set; } = "";
}

public sealed class AppSettingsDto
{
    public List<SavedConnectionDto> Connections { get; set; } = new();
    public SavedConnectionDto? LastSource { get; set; }
    public SavedConnectionDto? LastTarget { get; set; }
    public bool DarkMode { get; set; }
    public bool Arabic { get; set; } = true;
    public bool ShowIdentical { get; set; }
    public int ConnectTimeoutSeconds { get; set; } = 20;
}

public static class ConnectionStore
{
    private static string FilePath => Path.Combine(AppPaths.SettingsDirectory, "settings.json");

    public static AppSettingsDto Load()
    {
        try
        {
            AppPaths.EnsureAll();
            if (!File.Exists(FilePath)) return new AppSettingsDto();
            var json = File.ReadAllText(FilePath);
            var settings = JsonSerializer.Deserialize<AppSettingsDto>(json) ?? new AppSettingsDto();
            if (settings.ConnectTimeoutSeconds <= 0) settings.ConnectTimeoutSeconds = 20;
            return settings;
        }
        catch (Exception ex)
        {
            AppLog.Error("Loading settings failed", ex);
            return new AppSettingsDto();
        }
    }

    public static void Save(AppSettingsDto settings)
    {
        try
        {
            AppPaths.EnsureAll();
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            AppLog.Error("Saving settings failed", ex);
        }
    }

    public static SavedConnectionDto ToDto(ConnectionSettings cs, string name = "")
    {
        return new SavedConnectionDto
        {
            Name = string.IsNullOrEmpty(name) ? cs.Caption : name,
            Server = cs.Server,
            Database = cs.Database,
            Integrated = cs.IntegratedSecurity,
            User = cs.UserName,
            EncryptedPassword = string.IsNullOrEmpty(cs.Password) ? "" : Protect(cs.Password)
        };
    }

    public static ConnectionSettings FromDto(SavedConnectionDto dto)
    {
        return new ConnectionSettings
        {
            Server = dto.Server,
            Database = dto.Database,
            IntegratedSecurity = dto.Integrated,
            UserName = dto.User,
            Password = string.IsNullOrEmpty(dto.EncryptedPassword) ? "" : Unprotect(dto.EncryptedPassword)
        };
    }

    public static string Protect(string value)
    {
        try
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(encrypted);
        }
        catch (Exception ex)
        {
            AppLog.Error("Protecting password failed", ex);
            return "";
        }
    }

    public static string Unprotect(string value)
    {
        try
        {
            var bytes = Convert.FromBase64String(value);
            var plain = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex)
        {
            AppLog.Error("Unprotecting password failed", ex);
            return "";
        }
    }
}
