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
