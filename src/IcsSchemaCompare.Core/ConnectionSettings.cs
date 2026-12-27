using System;
using Microsoft.Data.SqlClient;

namespace IcsSchemaCompare.Core;

public sealed class ConnectionSettings
{
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public bool IntegratedSecurity { get; set; } = true;
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";
    public bool Encrypt { get; set; }
    public bool TrustServerCertificate { get; set; } = true;
    public int ConnectTimeoutSeconds { get; set; } = 20;

    public bool IsEmpty => string.IsNullOrWhiteSpace(Server) || string.IsNullOrWhiteSpace(Database);

    public string Caption => IsEmpty ? "" : Server + " · " + Database;

    /// <summary>Fills in safe values so a saved or older record can never blow up the dialog.</summary>
    public ConnectionSettings Normalize()
    {
        var copy = Clone();
        copy.Server = (copy.Server ?? "").Trim();
        copy.Database = (copy.Database ?? "").Trim();
        copy.UserName = (copy.UserName ?? "").Trim();
        copy.Password = copy.Password ?? "";
        if (copy.IntegratedSecurity)
        {
            copy.UserName = "";
            copy.Password = "";
        }
        if (copy.ConnectTimeoutSeconds <= 0) copy.ConnectTimeoutSeconds = 20;
        return copy;
    }

    public ConnectionSettings Clone() => new()
    {
        Server = Server,
        Database = Database,
        IntegratedSecurity = IntegratedSecurity,
        UserName = UserName,
        Password = Password,
        Encrypt = Encrypt,
        TrustServerCertificate = TrustServerCertificate,
        ConnectTimeoutSeconds = ConnectTimeoutSeconds
    };

    public string BuildConnectionString(string? databaseOverride = null)
    {
        var b = new SqlConnectionStringBuilder
        {
            DataSource = Server,
            InitialCatalog = string.IsNullOrEmpty(databaseOverride) ? Database : databaseOverride,
            IntegratedSecurity = IntegratedSecurity,
            Encrypt = Encrypt,
            TrustServerCertificate = TrustServerCertificate,
            ConnectTimeout = ConnectTimeoutSeconds,
            ApplicationName = "ICS Schema Compare",
            Pooling = true,
            MultipleActiveResultSets = false
        };
        if (!IntegratedSecurity)
        {
            b.UserID = UserName;
            b.Password = Password;
        }
        return b.ConnectionString;
    }
}

/// <summary>
/// Chooses which connection a dialog should start from and makes any record safe to use,
/// including an older or half-written one.
/// </summary>
public static class ConnectionPrefill
{
    public static ConnectionSettings Choose(ConnectionSettings? current, ConnectionSettings? remembered)
    {
        if (current != null && !current.IsEmpty) return current.Normalize();
        if (remembered != null && !remembered.IsEmpty) return remembered.Normalize();
        return new ConnectionSettings();
    }
}
