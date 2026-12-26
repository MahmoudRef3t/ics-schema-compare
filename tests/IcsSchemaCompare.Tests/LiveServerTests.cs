using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using IcsSchemaCompare.Core;
using Xunit;

namespace IcsSchemaCompare.Tests;

/// <summary>
/// Runs against a real SQL Server when ICS_TEST_SQL is set (CI provides a container).
/// Creates two throwaway databases, compares them, applies the script and re-compares.
/// </summary>
public class LiveServerTests
{
    private static string? Server => Environment.GetEnvironmentVariable("ICS_TEST_SQL");
    private static string User => Environment.GetEnvironmentVariable("ICS_TEST_SQL_USER") ?? "sa";
    private static string Password => Environment.GetEnvironmentVariable("ICS_TEST_SQL_PASSWORD") ?? "";

    private static ConnectionSettings Settings(string database) => new()
    {
        Server = Server!,
        Database = database,
        IntegratedSecurity = false,
        UserName = User,
        Password = Password,
        Encrypt = false,
        TrustServerCertificate = true,
        ConnectTimeoutSeconds = 60
    };

    private static async Task ExecAsync(string database, string sql)
    {
        using var conn = new Microsoft.Data.SqlClient.SqlConnection(Settings(database).BuildConnectionString());
        await conn.OpenAsync();
        using var cmd = new Microsoft.Data.SqlClient.SqlCommand(sql, conn) { CommandTimeout = 120 };
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task FullCompareAndApplyCycle()
    {
        if (string.IsNullOrEmpty(Server)) return; // no live server configured

        const string src = "ICS_TEST_SRC";
        const string tgt = "ICS_TEST_TGT";
        foreach (var db in new[] { src, tgt })
        {
            await ExecAsync("master", $"IF DB_ID('{db}') IS NOT NULL BEGIN ALTER DATABASE [{db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{db}]; END; CREATE DATABASE [{db}];");
        }

        var srcDdl = @"
CREATE TABLE dbo.ACC (ID int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ACC PRIMARY KEY, NAME nvarchar(100) NOT NULL, AMT decimal(18,2) NULL);
GO
CREATE TABLE dbo.CHILD (ID int NOT NULL CONSTRAINT PK_CHILD PRIMARY KEY, ACC_ID int NOT NULL);
GO
ALTER TABLE dbo.CHILD ADD CONSTRAINT FK_CHILD_ACC FOREIGN KEY (ACC_ID) REFERENCES dbo.ACC (ID);
GO
CREATE INDEX IX_ACC_NAME ON dbo.ACC (NAME);
GO
CREATE PROCEDURE dbo.SP_ACC_GET @ID int AS BEGIN SET NOCOUNT ON; SELECT ID, NAME FROM dbo.ACC WHERE ID = @ID; END
GO
CREATE VIEW dbo.VW_ACC AS SELECT ID, NAME FROM dbo.ACC
GO
CREATE FUNCTION dbo.FN_ACC_COUNT() RETURNS int AS BEGIN RETURN (SELECT COUNT(*) FROM dbo.ACC) END
GO
CREATE TRIGGER dbo.TR_ACC ON dbo.ACC AFTER INSERT AS BEGIN SET NOCOUNT ON; UPDATE dbo.ACC SET NAME = NAME WHERE ID = 0; END
GO
";

        var tgtDdl = @"
CREATE TABLE dbo.ACC (ID int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ACC PRIMARY KEY, NAME nvarchar(50) NOT NULL);
GO
CREATE TABLE dbo.OLD_TABLE (ID int NOT NULL);
GO
CREATE PROCEDURE dbo.SP_ACC_GET @ID int AS BEGIN SET NOCOUNT ON; SELECT ID FROM dbo.ACC WHERE ID = @ID; END
GO
";

        foreach (var statement in SplitOnGo(srcDdl)) await ExecAsync(src, statement);
        foreach (var statement in SplitOnGo(tgtDdl)) await ExecAsync(tgt, statement);

        var reader = new SchemaReader();
        var source = await reader.ReadAsync(Settings(src), null, CancellationToken.None);
        var target = await reader.ReadAsync(Settings(tgt), null, CancellationToken.None);

        Assert.Contains(source.Objects, o => o.Kind == ObjectKind.Table && o.Name == "ACC");
        Assert.Contains(source.Objects, o => o.Kind == ObjectKind.StoredProcedure && o.Name == "SP_ACC_GET");

        var result = new SchemaComparer().Compare(source, target);
        Assert.True(result.ChangedCount >= 5, "expected several differences, got " + result.ChangedCount);

        var plan = new ScriptBuilder().Build(result, null);
        var statements = plan.Statements.FindAll(s => !s.IsSeparator && !s.IsWarning);
        Assert.NotEmpty(statements);
        Assert.NotEmpty(plan.UndoStatements());

        var executor = new ScriptExecutor();
        var results = await executor.ExecuteAsync(Settings(tgt), statements, null, CancellationToken.None);
        var failures = results.FindAll(r => !r.Success);
        Assert.True(failures.Count == 0, "statements failed: " + string.Join(" | ", failures.ConvertAll(f => f.ObjectLabel + ": " + f.Error)));

        var after = await reader.ReadAsync(Settings(tgt), null, CancellationToken.None);
        var second = new SchemaComparer().Compare(source, after);
        Assert.Equal(0, second.ChangedCount);
    }

    private static IEnumerable<string> SplitOnGo(string script)
    {
        foreach (var part in script.Split(new[] { "\r\nGO", "\nGO" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = part.Trim();
            if (trimmed.Length > 0) yield return trimmed;
        }
    }
}
