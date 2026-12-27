using IcsSchemaCompare.Core;
using Xunit;

namespace IcsSchemaCompare.Tests;

public class ConnectionPrefillTests
{
    [Fact]
    public void Remembered_windows_auth_connection_carries_no_login()
    {
        var remembered = new ConnectionSettings
        {
            Server = "SRV-SQL01\\ICS",
            Database = "ACCOUNT",
            IntegratedSecurity = true,
            UserName = "leftover",
            Password = "leftover"
        };

        var chosen = ConnectionPrefill.Choose(null, remembered);

        Assert.True(chosen.IntegratedSecurity);
        Assert.Equal("SRV-SQL01\\ICS", chosen.Server);
        Assert.Equal("ACCOUNT", chosen.Database);
        Assert.Equal("", chosen.UserName);
        Assert.Equal("", chosen.Password);
    }

    [Fact]
    public void Remembered_sql_auth_connection_keeps_its_login()
    {
        var remembered = new ConnectionSettings
        {
            Server = "10.0.0.9,1433",
            Database = "ACCOUNT",
            IntegratedSecurity = false,
            UserName = "sa",
            Password = "secret"
        };

        var chosen = ConnectionPrefill.Choose(null, remembered);

        Assert.False(chosen.IntegratedSecurity);
        Assert.Equal("sa", chosen.UserName);
        Assert.Equal("secret", chosen.Password);
    }

    [Fact]
    public void A_legacy_record_with_missing_fields_does_not_throw()
    {
        var legacy = new ConnectionSettings
        {
            Server = null!,
            Database = null!,
            UserName = null!,
            Password = null!,
            ConnectTimeoutSeconds = 0
        };

        var chosen = ConnectionPrefill.Choose(null, legacy);

        Assert.Equal("", chosen.Server);
        Assert.Equal("", chosen.Database);
        Assert.Equal("", chosen.UserName);
        Assert.Equal(20, chosen.ConnectTimeoutSeconds);
    }

    [Fact]
    public void An_empty_remembered_record_opens_a_blank_dialog()
    {
        var chosen = ConnectionPrefill.Choose(null, new ConnectionSettings());

        Assert.True(chosen.IsEmpty);
        Assert.Equal(20, chosen.ConnectTimeoutSeconds);
    }

    [Fact]
    public void The_current_connection_wins_over_the_remembered_one()
    {
        var current = new ConnectionSettings { Server = "NOW", Database = "D1", IntegratedSecurity = false, UserName = "u" };
        var remembered = new ConnectionSettings { Server = "OLD", Database = "D2" };

        var chosen = ConnectionPrefill.Choose(current, remembered);

        Assert.Equal("NOW", chosen.Server);
        Assert.Equal("D1", chosen.Database);
    }

    [Fact]
    public void A_null_current_falls_back_to_the_remembered_record()
    {
        var remembered = new ConnectionSettings { Server = "OLD", Database = "D2" };

        var chosen = ConnectionPrefill.Choose(null, remembered);

        Assert.Equal("OLD", chosen.Server);
    }
}
