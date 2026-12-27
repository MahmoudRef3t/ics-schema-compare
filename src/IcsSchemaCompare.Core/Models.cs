using System.Collections.Generic;

namespace IcsSchemaCompare.Core;

public enum ObjectKind
{
    Schema = 0,
    Table = 1,
    View = 2,
    StoredProcedure = 3,
    Function = 4,
    Trigger = 5,
    Synonym = 6
}

public enum DiffStatus
{
    Same = 0,
    Different = 1,
    OnlyInSource = 2,
    OnlyInTarget = 3
}

public static class ObjectKindText
{
    public static string Plural(ObjectKind kind) => kind switch
    {
        ObjectKind.Schema => "Schemas",
        ObjectKind.Table => "Tables",
        ObjectKind.View => "Views",
        ObjectKind.StoredProcedure => "Stored Procedures",
        ObjectKind.Function => "Functions",
        ObjectKind.Trigger => "Triggers",
        ObjectKind.Synonym => "Synonyms",
        _ => kind.ToString()
    };

    public static string Singular(ObjectKind kind) => kind switch
    {
        ObjectKind.Schema => "Schema",
        ObjectKind.Table => "Table",
        ObjectKind.View => "View",
        ObjectKind.StoredProcedure => "Stored Procedure",
        ObjectKind.Function => "Function",
        ObjectKind.Trigger => "Trigger",
        ObjectKind.Synonym => "Synonym",
        _ => kind.ToString()
    };
}

public sealed class ColumnInfo
{
    public string Name { get; set; } = "";
    public string TypeName { get; set; } = "";
    public string TypeDeclaration { get; set; } = "";
    public bool IsNullable { get; set; }
    public bool IsIdentity { get; set; }
    public string IdentitySeed { get; set; } = "";
    public string IdentityIncrement { get; set; } = "";
    public bool IsComputed { get; set; }
    public string ComputedDefinition { get; set; } = "";
    public bool IsPersisted { get; set; }
    public string DefaultName { get; set; } = "";
    public string DefaultDefinition { get; set; } = "";
    public int Ordinal { get; set; }

    public string Signature()
    {
        var identity = IsIdentity ? "IDENTITY(" + IdentitySeed + "," + IdentityIncrement + ")" : "";
        var computed = IsComputed ? "COMPUTED(" + SqlText.Normalize(ComputedDefinition) + (IsPersisted ? ",PERSISTED" : "") + ")" : "";
        var def = string.IsNullOrEmpty(DefaultDefinition) ? "" : "DEFAULT(" + SqlText.Normalize(DefaultDefinition) + ")";
        return Name.ToUpperInvariant() + "|" + TypeDeclaration.ToLowerInvariant() + "|" + (IsNullable ? "NULL" : "NOTNULL") + "|" + identity + "|" + computed + "|" + def;
    }
}

public sealed class IndexColumn
{
    public string Name { get; set; } = "";
    public bool Descending { get; set; }
}

public sealed class IndexInfo
{
    public string Name { get; set; } = "";
    public bool IsUnique { get; set; }
    public bool IsClustered { get; set; }
    public bool IsPrimaryKey { get; set; }
    public bool IsUniqueConstraint { get; set; }
    public bool IsDisabled { get; set; }
    public string FilterDefinition { get; set; } = "";
    public List<IndexColumn> KeyColumns { get; set; } = new();
    public List<string> IncludedColumns { get; set; } = new();

    public string Signature()
    {
        var keys = string.Join(",", KeyColumns.ConvertAll(c => c.Name.ToUpperInvariant() + (c.Descending ? " DESC" : " ASC")));
        var inc = string.Join(",", IncludedColumns.ConvertAll(c => c.ToUpperInvariant()));
        var filter = string.IsNullOrEmpty(FilterDefinition) ? "" : SqlText.Normalize(FilterDefinition);
        return Name.ToUpperInvariant() + "|" + (IsUnique ? "UNIQUE" : "") + "|" + (IsClustered ? "CLUSTERED" : "NONCLUSTERED")
               + "|" + keys + "|" + inc + "|" + filter + "|" + (IsPrimaryKey ? "PK" : "") + (IsUniqueConstraint ? "UQ" : "");
    }
}

public sealed class ForeignKeyInfo
{
    public string Name { get; set; } = "";
    public List<string> Columns { get; set; } = new();
    public string ReferencedSchema { get; set; } = "";
    public string ReferencedTable { get; set; } = "";
    public List<string> ReferencedColumns { get; set; } = new();
    public string DeleteAction { get; set; } = "NO_ACTION";
    public string UpdateAction { get; set; } = "NO_ACTION";
    public bool IsNotTrusted { get; set; }
    public bool IsDisabled { get; set; }

    public string Signature()
    {
        return Name.ToUpperInvariant() + "|" + string.Join(",", Columns.ConvertAll(c => c.ToUpperInvariant()))
               + "->" + ReferencedSchema.ToUpperInvariant() + "." + ReferencedTable.ToUpperInvariant()
               + "(" + string.Join(",", ReferencedColumns.ConvertAll(c => c.ToUpperInvariant())) + ")"
               + "|" + DeleteAction + "|" + UpdateAction + "|" + (IsNotTrusted ? "NOTRUST" : "TRUST") + (IsDisabled ? "DISABLED" : "");
    }
}

public sealed class CheckInfo
{
    public string Name { get; set; } = "";
    public string Definition { get; set; } = "";
    public bool IsNotTrusted { get; set; }
    public bool IsDisabled { get; set; }

    public string Signature()
    {
        return Name.ToUpperInvariant() + "|" + SqlText.Normalize(Definition) + "|" + (IsNotTrusted ? "NOTRUST" : "TRUST") + (IsDisabled ? "DISABLED" : "");
    }
}

public sealed class TableInfo
{
    public List<ColumnInfo> Columns { get; set; } = new();
    public List<IndexInfo> Indexes { get; set; } = new();
    public List<ForeignKeyInfo> ForeignKeys { get; set; } = new();
    public List<CheckInfo> Checks { get; set; } = new();
}

public sealed class DbObject
{
    public ObjectKind Kind { get; set; }
    public string Schema { get; set; } = "";
    public string Name { get; set; } = "";
    public string ModuleDefinition { get; set; } = "";
    public bool UsesAnsiNulls { get; set; } = true;
    public bool UsesQuotedIdentifier { get; set; } = true;
    public bool IsEncrypted { get; set; }
    public TableInfo Table { get; set; } = new();

    public string FullName => Kind == ObjectKind.Schema || string.IsNullOrEmpty(Schema) ? Name : Schema + "." + Name;
    public string Key => ((int)Kind) + "|" + Schema.ToUpperInvariant() + "|" + Name.ToUpperInvariant();
    public string KindText => ObjectKindText.Singular(Kind);
}

public sealed class SchemaSnapshot
{
    public string ServerName { get; set; } = "";
    public string DatabaseName { get; set; } = "";
    public string ProductVersion { get; set; } = "";
    public int CompatibilityLevel { get; set; }
    public List<DbObject> Objects { get; set; } = new();
    public Dictionary<string, DbObject> ByKey { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTime ReadAt { get; set; } = DateTime.Now;

    public string Caption => string.IsNullOrEmpty(ServerName) ? DatabaseName : ServerName + " · " + DatabaseName;

    public void Index()
    {
        ByKey = new Dictionary<string, DbObject>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in Objects) ByKey[o.Key] = o;
    }

    public DbObject? Find(ObjectKind kind, string schema, string name)
    {
        var key = ((int)kind) + "|" + schema.ToUpperInvariant() + "|" + name.ToUpperInvariant();
        return ByKey.TryGetValue(key, out var o) ? o : null;
    }
}

public sealed class DiffEntry
{
    public ObjectKind Kind { get; set; }
    public string Schema { get; set; } = "";
    public string Name { get; set; } = "";
    public DbObject? Source { get; set; }
    public DbObject? Target { get; set; }
    public DiffStatus Status { get; set; }
    public List<string> Details { get; set; } = new();

    public string FullName => Kind == ObjectKind.Schema || string.IsNullOrEmpty(Schema) ? Name : Schema + "." + Name;
    public string Key => ((int)Kind) + "|" + Schema.ToUpperInvariant() + "|" + Name.ToUpperInvariant();
    public string KindText => ObjectKindText.Singular(Kind);
}

public sealed class ComparisonResult
{
    public List<DiffEntry> Entries { get; set; } = new();
    public int SourceObjectCount { get; set; }
    public int TargetObjectCount { get; set; }

    public int ChangedCount => Entries.FindAll(e => e.Status != DiffStatus.Same).Count;

    public int CountByStatus(DiffStatus status) => Entries.FindAll(e => e.Status == status).Count;

    public int CountByKind(ObjectKind kind) => Entries.FindAll(e => e.Kind == kind && e.Status != DiffStatus.Same).Count;

    public int CountByKindAndStatus(ObjectKind kind, DiffStatus status) => Entries.FindAll(e => e.Kind == kind && e.Status == status).Count;
}

public sealed class ScriptStatement
{
    public string Text { get; set; } = "";
    public string UndoText { get; set; } = "";
    public string ObjectKey { get; set; } = "";
    public string ObjectLabel { get; set; } = "";
    public string ObjectKindLabel { get; set; } = "";
    public int Order { get; set; }
    public bool IsSeparator { get; set; }
    public string SeparatorTitle { get; set; } = "";
    public bool IsWarning { get; set; }
    public int AddedLines { get; set; }
    public int RemovedLines { get; set; }
    public string OldText { get; set; } = "";
}

public sealed class ScriptPlan
{
    public List<ScriptStatement> Statements { get; set; } = new();
    public int ObjectCount { get; set; }

    public string BuildText(bool includeGo)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var s in Statements)
        {
            if (s.IsSeparator)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.AppendLine("-- ------------------------------------------------------------");
                sb.AppendLine("-- " + s.SeparatorTitle);
                sb.AppendLine("-- ------------------------------------------------------------");
                continue;
            }
            if (s.IsWarning)
            {
                sb.AppendLine("-- " + s.Text);
                continue;
            }
            sb.AppendLine(s.Text);
            if (includeGo) sb.AppendLine("GO");
        }
        return sb.ToString();
    }

    public List<ScriptStatement> UndoStatements()
    {
        var list = new List<ScriptStatement>();
        for (int i = Statements.Count - 1; i >= 0; i--)
        {
            var s = Statements[i];
            if (s.IsSeparator || s.IsWarning) continue;
            if (string.IsNullOrWhiteSpace(s.UndoText)) continue;
            // one undo entry can need several batches: SET options have to run before a module body
            foreach (var part in s.UndoText.Split(new[] { "\nGO\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                var text = part.Trim();
                if (text.Length == 0) continue;
                list.Add(new ScriptStatement
                {
                    Text = text,
                    ObjectKey = s.ObjectKey,
                    ObjectLabel = s.ObjectLabel,
                    ObjectKindLabel = s.ObjectKindLabel,
                    Order = s.Order
                });
            }
        }
        return list;
    }
}
