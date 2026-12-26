using IcsSchemaCompare.Core;
using Xunit;

namespace IcsSchemaCompare.Tests;

public class NormalizerTests
{
    [Fact]
    public void WhitespaceAndCommentsAreNotDifferences()
    {
        var a = "CREATE PROCEDURE [dbo].[P] AS\r\nBEGIN\r\n    SELECT 1;\r\nEND";
        var b = "create procedure [dbo].[P]\n  as  begin\n\n select 1 ;\nend  -- trailing comment";
        Assert.Equal(SqlText.NormalizeModule(a), SqlText.NormalizeModule(b));
    }

    [Fact]
    public void RealCodeChangeIsADifference()
    {
        var a = "CREATE PROCEDURE [dbo].[P] AS BEGIN SELECT 1; END";
        var b = "CREATE PROCEDURE [dbo].[P] AS BEGIN SELECT 2; END";
        Assert.NotEqual(SqlText.NormalizeModule(a), SqlText.NormalizeModule(b));
    }

    [Fact]
    public void StringLiteralsStayCaseSensitive()
    {
        var a = "CREATE VIEW [dbo].[V] AS SELECT 'ABC' AS X";
        var b = "CREATE VIEW [dbo].[V] AS SELECT 'abc' AS X";
        Assert.NotEqual(SqlText.NormalizeModule(a), SqlText.NormalizeModule(b));
    }

    [Fact]
    public void CreateAndAlterCompareEqual()
    {
        var a = "CREATE PROCEDURE [dbo].[P] AS BEGIN SELECT 1; END";
        var b = "ALTER PROCEDURE [dbo].[P] AS BEGIN SELECT 1; END";
        Assert.Equal(SqlText.NormalizeModule(a), SqlText.NormalizeModule(b));
    }

    [Fact]
    public void ToAlterScriptReplacesLeadingCreate()
    {
        var src = "CREATE PROCEDURE [dbo].[P]\nAS\nBEGIN\n SELECT 1;\nEND";
        var altered = SqlText.ToAlterScript(src);
        Assert.StartsWith("ALTER PROCEDURE", altered);
        Assert.Contains("SELECT 1", altered);
    }

    [Fact]
    public void ToAlterScriptHandlesCreateOrAlter()
    {
        var src = "CREATE OR ALTER PROCEDURE [dbo].[P] AS BEGIN SELECT 1; END";
        var altered = SqlText.ToAlterScript(src);
        Assert.StartsWith("ALTER PROCEDURE", altered);
    }

    [Fact]
    public void ToAlterScriptKeepsCommentsBeforeCreate()
    {
        var src = "-- header comment\nCREATE VIEW [dbo].[V] AS SELECT 1 AS X";
        var altered = SqlText.ToAlterScript(src);
        Assert.Contains("ALTER VIEW", altered);
        Assert.Contains("header comment", altered);
    }

    [Fact]
    public void LineDiffMarksAddedAndRemoved()
    {
        var oldText = "A\nB\nC";
        var newText = "A\nB2\nC\nD";
        var diff = LineDiffer.Diff(oldText, newText);
        Assert.Contains(diff, d => d.Kind == DiffLineKind.Added && d.Text == "B2");
        Assert.Contains(diff, d => d.Kind == DiffLineKind.Removed && d.Text == "B");
        Assert.Contains(diff, d => d.Kind == DiffLineKind.Added && d.Text == "D");
    }
}
