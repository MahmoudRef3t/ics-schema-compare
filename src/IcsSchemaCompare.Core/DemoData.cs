using System;
using System.Collections.Generic;
using IcsSchemaCompare.Core;

namespace IcsSchemaCompare.Core;

/// <summary>
/// Synthetic snapshots used by --demo (screenshots / smoke runs) so the real window can be
/// rendered and inspected without a database. Numbers mirror Mahmoud's real database.
/// </summary>
public static class DemoData
{
    private const string GlPostSource = @"ALTER PROCEDURE [dbo].[SP_GL_POST]
    @ACCOUNT_ID int,
    @AMOUNT decimal(18,2),
    @POST_DATE datetime = NULL,
    @BRANCH_ID int = 1
AS
BEGIN
    SET NOCOUNT ON;
    IF @POST_DATE IS NULL
        SET @POST_DATE = GETDATE();

    INSERT INTO GL_COST (ACC_ID, AMT)
    SELECT @ACCOUNT_ID, @AMOUNT;

    INSERT INTO GL_COST (ACC_ID, AMT, POST_DATE, BRANCH_ID)
    SELECT @ACCOUNT_ID, @AMOUNT, @POST_DATE, @BRANCH_ID;

    UPDATE ACC_JOURNAL SET POSTED = 1
    WHERE ACC_ID = @ACCOUNT_ID;
END";

    private const string GlPostTarget = @"ALTER PROCEDURE [dbo].[SP_GL_POST]
    @ACCOUNT_ID int,
    @AMOUNT decimal(18,2)
AS
BEGIN
    SET NOCOUNT ON;

    INSERT INTO GL_COST (ACC_ID, AMT)
    SELECT @ACCOUNT_ID, @AMOUNT;

    UPDATE ACC_JOURNAL SET POSTED = 1
    WHERE ACC_ID = @ACCOUNT_ID;
END";

    public static SchemaSnapshot BuildSource() => Build(true);
    public static SchemaSnapshot BuildTarget() => Build(false);

    private static SchemaSnapshot Build(bool source)
    {
        var snap = new SchemaSnapshot
        {
            ServerName = source ? "SRV-SQL01\\ICS" : "SRV-SQL02\\ICS",
            DatabaseName = source ? "ACCOUNT" : "ACCOUNT_CITYLAND",
            ProductVersion = "10.50.6000.34",
            CompatibilityLevel = 100
        };

        var schemas = new List<string>
        {
            "dbo", "10", "101", "102", "2", "3", "5", "7", "11", "12", "13", "15", "16", "17",
            "18", "19", "20", "21", "22", "25", "26", "27", "30", "31", "32", "40", "41"
        };
        foreach (var s in schemas)
        {
            if (!source && s == "102") continue; // 102 only in source -> schema diff
            snap.Objects.Add(new DbObject { Kind = ObjectKind.Schema, Schema = s, Name = s });
        }

        for (int i = 0; i < 130; i++)
        {
            var name = ProcName(i);
            var schema = ProcSchema(i);
            snap.Objects.Add(Proc(schema, name, i == 0 ? (source ? GlPostSource : GlPostTarget) : ProcBody(name, i, source)));
        }
        if (source)
        {
            for (int i = 0; i < 77; i++) snap.Objects.Add(Proc(ProcSchema(i), "SP_SRC_ONLY_" + i.ToString("000"), ProcBody("SP_SRC_ONLY_" + i, i, true)));
        }
        else
        {
            for (int i = 0; i < 29; i++) snap.Objects.Add(Proc(ProcSchema(i), "SP_TGT_ONLY_" + i.ToString("000"), ProcBody("SP_TGT_ONLY_" + i, i, false)));
        }

        const int procFiller = 3240 - 130 - 77;
        for (int i = 0; i < procFiller; i++)
            snap.Objects.Add(Proc("dbo", "SP_FILLER_" + i.ToString("0000"), ProcBody("SP_FILLER_" + i, i, true)));

        for (int i = 0; i < 12; i++)
        {
            var name = "ACC_T" + i.ToString("00");
            snap.Objects.Add(Table(name, source, i));
        }
        if (source)
        {
            for (int i = 0; i < 4; i++) snap.Objects.Add(Table("ACC_SRC_T" + i, true, i));
        }
        else
        {
            for (int i = 0; i < 2; i++) snap.Objects.Add(Table("ACC_TGT_T" + i, false, i));
        }
        const int tableFiller = 575 - 12 - 4;
        for (int i = 0; i < tableFiller; i++) snap.Objects.Add(Table("ACC_FILL_" + i.ToString("000"), true, 0));

        for (int i = 0; i < 6; i++)
            snap.Objects.Add(Module(ObjectKind.View, "dbo", "VW_ACC_" + i.ToString("00"), "CREATE VIEW [dbo].[VW_ACC_" + i + "] AS SELECT * FROM ACC_T00" + (source ? " WHERE 1=1" : "")));
        if (source)
        {
            snap.Objects.Add(Module(ObjectKind.View, "dbo", "VW_SRC_ONLY", "CREATE VIEW [dbo].[VW_SRC_ONLY] AS SELECT 1 AS X"));
            snap.Objects.Add(Module(ObjectKind.View, "sales", "VW_SRC_ONLY_2", "CREATE VIEW [sales].[VW_SRC_ONLY_2] AS SELECT 2 AS X"));
        }
        else
        {
            snap.Objects.Add(Module(ObjectKind.View, "dbo", "VW_TGT_ONLY", "CREATE VIEW [dbo].[VW_TGT_ONLY] AS SELECT 1 AS X"));
        }
        for (int i = 0; i < 83 - 6 - 2; i++)
            snap.Objects.Add(Module(ObjectKind.View, "dbo", "VW_FILL_" + i.ToString("000"), "CREATE VIEW [dbo].[VW_FILL_" + i + "] AS SELECT 1 AS X"));

        snap.Objects.Add(Module(ObjectKind.Function, "dbo", "FN_ACC_BAL", "CREATE FUNCTION [dbo].[FN_ACC_BAL](@id int) RETURNS decimal(18,2) AS BEGIN RETURN (SELECT SUM(AMT) FROM GL_COST WHERE ACC_ID = @id)" + (source ? "" : " + 0") + " END"));
        if (source) snap.Objects.Add(Module(ObjectKind.Function, "dbo", "FN_SRC_ONLY", "CREATE FUNCTION [dbo].[FN_SRC_ONLY]() RETURNS int AS BEGIN RETURN 1 END"));
        for (int i = 0; i < 12; i++)
            snap.Objects.Add(Module(ObjectKind.Function, "dbo", "FN_FILL_" + i.ToString("00"), "CREATE FUNCTION [dbo].[FN_FILL_" + i + "]() RETURNS int AS BEGIN RETURN 1 END"));

        for (int i = 0; i < 2; i++)
            snap.Objects.Add(Module(ObjectKind.Trigger, "dbo", "TR_ACC_" + i.ToString("00"), "CREATE TRIGGER [dbo].[TR_ACC_" + i + "] ON [dbo].[ACC_T00] AFTER INSERT AS BEGIN SET NOCOUNT ON;" + (source ? " UPDATE ACC_JOURNAL SET POSTED = 1;" : "") + " END"));
        if (source) snap.Objects.Add(Module(ObjectKind.Trigger, "dbo", "TR_SRC_ONLY", "CREATE TRIGGER [dbo].[TR_SRC_ONLY] ON [dbo].[ACC_T00] AFTER INSERT AS BEGIN SET NOCOUNT ON; END"));
        else snap.Objects.Add(Module(ObjectKind.Trigger, "dbo", "TR_TGT_ONLY", "CREATE TRIGGER [dbo].[TR_TGT_ONLY] ON [dbo].[ACC_T00] AFTER INSERT AS BEGIN SET NOCOUNT ON; END"));
        for (int i = 0; i < 82; i++)
            snap.Objects.Add(Module(ObjectKind.Trigger, "dbo", "TR_FILL_" + i.ToString("000"), "CREATE TRIGGER [dbo].[TR_FILL_" + i + "] ON [dbo].[ACC_T00] AFTER INSERT AS BEGIN SET NOCOUNT ON; END"));

        snap.Index();
        return snap;
    }

    private static string ProcName(int i)
    {
        var names = new[]
        {
            "SP_GL_POST", "SP_ACC_SAVE", "SP_INV_POST", "SP_ST_ISSUE_ADD", "SP_CLINIC_VISIT_SAVE",
            "SP_REP_TRIAL_BALANCE", "SP_HR_ATTENDANCE", "SP_GL_REVERSE", "SP_ACC_STATEMENT", "SP_ST_ISSUE_PRINT",
            "SP_SYS_USER_LOGIN", "SP_CLINIC_PATIENT_ADD", "SP_GL_CLOSE_YEAR", "SP_INV_PRINT_A4"
        };
        if (i < names.Length) return names[i];
        return "SP_ACC_" + i.ToString("0000");
    }

    private static string ProcSchema(int i)
    {
        switch (i % 7)
        {
            case 0:
            case 1:
            case 2:
            case 3:
                return "dbo";
            case 4:
                return "sales";
            case 5:
                return "inv";
            default:
                return i % 2 == 0 ? "hr" : "gl";
        }
    }

    private static DbObject Proc(string schema, string name, string body) => new()
    {
        Kind = ObjectKind.StoredProcedure,
        Schema = schema,
        Name = name,
        ModuleDefinition = body
    };

    private static string ProcBody(string name, int seed, bool source) => @"CREATE PROCEDURE [dbo].[" + name + @"]
    @ID int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT * FROM GL_COST WHERE ACC_ID = @ID" + (source ? " AND AMT <> 0" : "") + @";
END";

    private static DbObject Module(ObjectKind kind, string schema, string name, string body) => new()
    {
        Kind = kind,
        Schema = schema,
        Name = name,
        ModuleDefinition = body
    };

    private static DbObject Table(string name, bool source, int seed)
    {
        var o = new DbObject { Kind = ObjectKind.Table, Schema = "dbo", Name = name };
        o.Table.Columns.Add(new ColumnInfo { Name = "ID", TypeName = "int", TypeDeclaration = "int", IsNullable = false, IsIdentity = true, IdentitySeed = "1", IdentityIncrement = "1", Ordinal = 1 });
        o.Table.Columns.Add(new ColumnInfo { Name = "ACC_ID", TypeName = "int", TypeDeclaration = "int", IsNullable = false, Ordinal = 2 });
        o.Table.Columns.Add(new ColumnInfo { Name = "AMT", TypeName = "decimal", TypeDeclaration = "decimal(18,2)", IsNullable = true, Ordinal = 3 });
        if (source) o.Table.Columns.Add(new ColumnInfo { Name = "BRANCH_ID", TypeName = "int", TypeDeclaration = "int", IsNullable = true, Ordinal = 4 });
        o.Table.Indexes.Add(new IndexInfo
        {
            Name = "PK_" + name,
            IsUnique = true,
            IsClustered = true,
            IsPrimaryKey = true,
            KeyColumns = { new IndexColumn { Name = "ID" } }
        });
        return o;
    }
}
