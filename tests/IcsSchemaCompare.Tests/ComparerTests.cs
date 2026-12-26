using System.Collections.Generic;
using IcsSchemaCompare.Core;
using Xunit;

namespace IcsSchemaCompare.Tests;

public class ComparerTests
{
    private static DbObject Proc(string schema, string name, string body) => new()
    {
        Kind = ObjectKind.StoredProcedure,
        Schema = schema,
        Name = name,
        ModuleDefinition = body
    };

    private static DbObject Table(string name, params string[] columns)
    {
        var t = new DbObject { Kind = ObjectKind.Table, Schema = "dbo", Name = name };
        int i = 1;
        foreach (var c in columns)
        {
            var parts = c.Split(':');
            t.Table.Columns.Add(new ColumnInfo
            {
                Name = parts[0],
                TypeName = parts[1],
                TypeDeclaration = parts[1],
                IsNullable = parts.Length > 2 && parts[2] == "null",
                Ordinal = i++
            });
        }
        return t;
    }

    private static SchemaSnapshot Snapshot(params DbObject[] objects)
    {
        var s = new SchemaSnapshot();
        s.Objects.AddRange(objects);
        s.Index();
        return s;
    }

    [Fact]
    public void IdenticalModulesAreSame()
    {
        var a = Snapshot(Proc("dbo", "P", "CREATE PROCEDURE [dbo].[P] AS BEGIN SELECT 1; END"));
        var b = Snapshot(Proc("dbo", "P", "alter procedure [dbo].[P]\nas\nbegin\n  select 1;\nend"));
        var result = new SchemaComparer().Compare(a, b);
        Assert.Single(result.Entries);
        Assert.Equal(DiffStatus.Same, result.Entries[0].Status);
        Assert.Equal(0, result.ChangedCount);
    }

    [Fact]
    public void ChangedModuleIsDifferent()
    {
        var a = Snapshot(Proc("dbo", "P", "CREATE PROCEDURE [dbo].[P] AS BEGIN SELECT 1; END"));
        var b = Snapshot(Proc("dbo", "P", "CREATE PROCEDURE [dbo].[P] AS BEGIN SELECT 2; END"));
        var result = new SchemaComparer().Compare(a, b);
        Assert.Equal(DiffStatus.Different, result.Entries[0].Status);
        Assert.Equal(1, result.ChangedCount);
    }

    [Fact]
    public void OnlyInSourceAndTargetAreCounted()
    {
        var a = Snapshot(Proc("dbo", "P1", "CREATE PROCEDURE [dbo].[P1] AS BEGIN SELECT 1; END"));
        var b = Snapshot(Proc("dbo", "P2", "CREATE PROCEDURE [dbo].[P2] AS BEGIN SELECT 1; END"));
        var result = new SchemaComparer().Compare(a, b);
        Assert.Equal(1, result.CountByStatus(DiffStatus.OnlyInSource));
        Assert.Equal(1, result.CountByStatus(DiffStatus.OnlyInTarget));
        Assert.Equal(2, result.ChangedCount);
    }

    [Fact]
    public void TableColumnChangeIsOneChangedObject()
    {
        var a = Snapshot(Table("T", "ID:int", "AMT:decimal(18,2):null", "BRANCH:int:null"));
        var b = Snapshot(Table("T", "ID:int", "AMT:decimal(18,2):null"));
        var result = new SchemaComparer().Compare(a, b);
        Assert.Equal(1, result.ChangedCount);
        Assert.Contains(result.Entries[0].Details, d => d.Contains("Column added"));
    }

    [Fact]
    public void ScriptForOnlyInSourceCreatesAndUndoDrops()
    {
        var a = Snapshot(Proc("dbo", "P", "CREATE PROCEDURE [dbo].[P] AS BEGIN SELECT 1; END"));
        var b = Snapshot();
        var result = new SchemaComparer().Compare(a, b);
        var plan = new ScriptBuilder().Build(result, null);
        var statements = plan.Statements.FindAll(s => !s.IsSeparator && !s.IsWarning);
        Assert.Single(statements);
        Assert.Contains("CREATE PROCEDURE", statements[0].Text);
        Assert.Contains("DROP PROCEDURE", statements[0].UndoText);
    }

    [Fact]
    public void ScriptForChangedModuleUsesAlterAndUndoRestoresOldBody()
    {
        var a = Snapshot(Proc("dbo", "P", "CREATE PROCEDURE [dbo].[P] AS BEGIN SELECT 2; END"));
        var b = Snapshot(Proc("dbo", "P", "CREATE PROCEDURE [dbo].[P] AS BEGIN SELECT 1; END"));
        var result = new SchemaComparer().Compare(a, b);
        var plan = new ScriptBuilder().Build(result, null);
        var statements = plan.Statements.FindAll(s => !s.IsSeparator && !s.IsWarning);
        Assert.Single(statements);
        Assert.StartsWith("ALTER PROCEDURE", statements[0].Text);
        Assert.Contains("SELECT 2", statements[0].Text);
        Assert.StartsWith("ALTER PROCEDURE", statements[0].UndoText);
        Assert.Contains("SELECT 1", statements[0].UndoText);
    }

    [Fact]
    public void GeneratedScriptsAvoidSql2012PlusSyntax()
    {
        var a = Snapshot(
            Proc("dbo", "P", "CREATE PROCEDURE [dbo].[P] AS BEGIN SELECT 1; END"),
            Table("T", "ID:int", "AMT:decimal(18,2):null"));
        var b = Snapshot(Table("T", "ID:int"));
        var result = new SchemaComparer().Compare(a, b);
        var plan = new ScriptBuilder().Build(result, null);
        var text = plan.BuildText(true).ToUpperInvariant();
        Assert.DoesNotContain("CREATE OR ALTER", text);
        Assert.DoesNotContain("OFFSET", text);
        Assert.DoesNotContain("IIF(", text);
        Assert.DoesNotContain("CONCAT(", text);
        Assert.DoesNotContain("TRY_CONVERT", text);
        Assert.DoesNotContain("STRING_AGG", text);
    }
}
