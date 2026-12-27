using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace IcsSchemaCompare.Core;

public sealed class ScriptBuilder
{
    public ScriptPlan Build(ComparisonResult result, ISet<string>? selectedKeys)
    {
        var blocks = new List<Block>();
        foreach (var e in result.Entries)
        {
            if (e.Status == DiffStatus.Same) continue;
            if (selectedKeys != null && !selectedKeys.Contains(e.Key)) continue;
            var list = BuildEntry(e);
            if (list.Count == 0) continue;
            blocks.Add(new Block { Order = BlockOrder(e), Entry = e, Statements = list, Action = ActionLabel(e) });
        }

        blocks.Sort((a, b) =>
        {
            var c = a.Order.CompareTo(b.Order);
            if (c != 0) return c;
            c = string.Compare(a.Entry.Schema, b.Entry.Schema, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            return string.Compare(a.Entry.Name, b.Entry.Name, StringComparison.OrdinalIgnoreCase);
        });

        var plan = new ScriptPlan { ObjectCount = blocks.Count };
        int index = 0;
        foreach (var block in blocks)
        {
            index++;
            plan.Statements.Add(new ScriptStatement
            {
                IsSeparator = true,
                SeparatorTitle = index + " / " + blocks.Count + "  ·  " + block.Entry.KindText + " " + block.Entry.FullName + "  ·  " + block.Action
            });
            foreach (var st in block.Statements)
            {
                st.ObjectKey = block.Entry.Key;
                st.ObjectLabel = block.Entry.KindText + " " + block.Entry.FullName;
                st.ObjectKindLabel = block.Entry.KindText;
                plan.Statements.Add(st);
            }
        }
        return plan;
    }

    private static int BlockOrder(DiffEntry e)
    {
        if (e.Status == DiffStatus.OnlyInTarget)
        {
            return e.Kind switch
            {
                ObjectKind.Trigger => 180,
                ObjectKind.Synonym => 184,
                ObjectKind.StoredProcedure => 181,
                ObjectKind.Function => 182,
                ObjectKind.View => 183,
                ObjectKind.Table => 190,
                ObjectKind.Schema => 195,
                _ => 199
            };
        }
        return e.Kind switch
        {
            ObjectKind.Schema => 10,
            ObjectKind.Table => 20,
            ObjectKind.View => 60,
            ObjectKind.Function => 70,
            ObjectKind.StoredProcedure => 80,
            ObjectKind.Trigger => 90,
            ObjectKind.Synonym => 65,
            _ => 99
        };
    }

    private static string ActionLabel(DiffEntry e)
    {
        if (e.Kind == ObjectKind.Schema)
            return e.Status == DiffStatus.OnlyInSource ? "CREATE SCHEMA" : "DROP SCHEMA";
        if (e.Kind == ObjectKind.Synonym)
            return e.Status switch
            {
                DiffStatus.OnlyInSource => "CREATE SYNONYM",
                DiffStatus.OnlyInTarget => "DROP SYNONYM",
                _ => "ALTER SYNONYM"
            };
        if (e.Kind == ObjectKind.Table)
            return e.Status switch
            {
                DiffStatus.OnlyInSource => "CREATE TABLE",
                DiffStatus.OnlyInTarget => "DROP TABLE",
                _ => "ALTER TABLE"
            };
        var verb = e.Kind switch
        {
            ObjectKind.View => "VIEW",
            ObjectKind.Function => "FUNCTION",
            ObjectKind.StoredProcedure => "PROCEDURE",
            ObjectKind.Trigger => "TRIGGER",
            _ => "OBJECT"
        };
        return e.Status switch
        {
            DiffStatus.OnlyInSource => "CREATE " + verb,
            DiffStatus.OnlyInTarget => "DROP " + verb,
            _ => "ALTER " + verb
        };
    }

    private List<ScriptStatement> BuildEntry(DiffEntry e)
    {
        var list = new List<ScriptStatement>();
        switch (e.Kind)
        {
            case ObjectKind.Schema:
                BuildSchema(e, list);
                break;
            case ObjectKind.Table:
                BuildTable(e, list);
                break;
            case ObjectKind.Synonym:
                BuildSynonym(e, list);
                break;
            default:
                BuildModule(e, list);
                break;
        }
        return list;
    }

    private void BuildSynonym(DiffEntry e, List<ScriptStatement> list)
    {
        if (e.Status == DiffStatus.OnlyInSource && e.Source != null)
        {
            list.Add(S(CreateSynonymText(e.Source), DropSynonymText(e.Source), 65));
            return;
        }
        if (e.Status == DiffStatus.OnlyInTarget && e.Target != null)
        {
            list.Add(S("-- تحذير: الـ synonym " + e.FullName + " موجود في الهدف فقط وسيتم حذفه", "", 184, warning: true));
            list.Add(S(DropSynonymText(e.Target), CreateSynonymText(e.Target), 184));
            return;
        }
        if (e.Source == null || e.Target == null) return;
        // a synonym cannot be altered: drop and recreate
        list.Add(S(DropSynonymText(e.Target), CreateSynonymText(e.Target), 65));
        list.Add(S(CreateSynonymText(e.Source), DropSynonymText(e.Source), 65));
    }

    public static string CreateSynonymText(DbObject o) => "CREATE SYNONYM " + TRef(o) + " FOR " + o.ModuleDefinition;

    public static string DropSynonymText(DbObject o) => "DROP SYNONYM " + TRef(o);

    private void BuildSchema(DiffEntry e, List<ScriptStatement> list)
    {
        var name = e.Schema;
        if (e.Status == DiffStatus.OnlyInSource)
        {
            list.Add(S("CREATE SCHEMA " + Q(name), "DROP SCHEMA " + Q(name), 10));
        }
        else if (e.Status == DiffStatus.OnlyInTarget)
        {
            list.Add(S("-- تحذير: الـ schema موجود في الهدف فقط. الحذف يفشل لو فيه objects جواه", "", 10, warning: true));
            list.Add(S("DROP SCHEMA " + Q(name), "CREATE SCHEMA " + Q(name), 10));
        }
    }

    private void BuildTable(DiffEntry e, List<ScriptStatement> list)
    {
        if (e.Status == DiffStatus.OnlyInSource && e.Source != null)
        {
            var src = e.Source;
            list.Add(S(CreateTableText(src), DropTableText(src), 20));
            foreach (var idx in src.Table.Indexes.Where(i => !i.IsPrimaryKey && !i.IsUniqueConstraint))
                list.Add(S(CreateIndexText(src, idx), DropIndexText(src, idx), 40));
            foreach (var fk in src.Table.ForeignKeys)
                list.Add(S(CreateForeignKeyText(src, fk), DropConstraintText(src, fk.Name), 50));
            foreach (var ck in src.Table.Checks)
                list.Add(S(CreateCheckText(src, ck), DropConstraintText(src, ck.Name), 55));
            return;
        }

        if (e.Status == DiffStatus.OnlyInTarget && e.Target != null)
        {
            var tgt = e.Target;
            list.Add(S("-- تحذير: الجدول موجود في الهدف فقط وسيتم حذفه مع بياناته", "", 190, warning: true));
            list.Add(S(DropTableText(tgt), RecreateTableText(tgt), 190));
            return;
        }

        if (e.Source == null || e.Target == null) return;
        var s = e.Source;
        var t = e.Target;
        var st = s.Table;
        var tt = t.Table;
        var tCols = tt.Columns.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var sCols = st.Columns.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var c in st.Columns.Where(c => !tCols.ContainsKey(c.Name)))
        {
            if (!c.IsNullable && !c.IsComputed && string.IsNullOrEmpty(c.DefaultDefinition))
                list.Add(S("-- تحذير: العمود " + c.Name + " NOT NULL بدون DEFAULT وقد يفشل على جدول به بيانات", "", 30, warning: true));
            list.Add(S(AddColumnText(s, c), DropColumnText(s, c.Name), 30));
        }

        foreach (var c in tt.Columns.Where(c => !sCols.ContainsKey(c.Name)))
        {
            list.Add(S("-- تحذير: العمود " + c.Name + " موجود في الهدف فقط وسيتم حذفه", "", 30, warning: true));
            list.Add(S(DropColumnText(t, c.Name), AddColumnText(t, c), 30));
        }

        foreach (var c in st.Columns.Where(c => tCols.ContainsKey(c.Name)))
        {
            var old = tCols[c.Name];
            if (string.Equals(c.Signature(), old.Signature(), StringComparison.Ordinal)) continue;

            if (c.IsComputed || old.IsComputed)
            {
                list.Add(S(DropColumnText(t, c.Name), AddColumnText(t, old), 30));
                list.Add(S(AddColumnText(s, c), DropColumnText(s, c.Name), 30));
                continue;
            }

            if (c.IsIdentity != old.IsIdentity)
                list.Add(S("-- تحذير: العمود " + c.Name + " مختلف في IDENTITY وتغييره يحتاج إعادة بناء الجدول", "", 30, warning: true));
            else if (c.IsIdentity)
            {
                if (c.IdentitySeed != old.IdentitySeed || c.IdentityIncrement != old.IdentityIncrement)
                    list.Add(S("-- تحذير: العمود " + c.Name + " مختلف في IDENTITY(" + c.IdentitySeed + "," + c.IdentityIncrement + ") ويحتاج إعادة بناء الجدول", "", 30, warning: true));
            }

            var typeChanged = !string.Equals(c.TypeDeclaration, old.TypeDeclaration, StringComparison.OrdinalIgnoreCase);
            var nullChanged = c.IsNullable != old.IsNullable;
            if (typeChanged || nullChanged)
            {
                list.Add(S(AlterColumnText(s, c), AlterColumnText(t, old), 30));
            }

            var newDefault = SqlText.Normalize(c.DefaultDefinition);
            var oldDefault = SqlText.Normalize(old.DefaultDefinition);
            if (!string.Equals(newDefault, oldDefault, StringComparison.Ordinal))
            {
                if (!string.IsNullOrEmpty(old.DefaultDefinition))
                    list.Add(S(DropConstraintText(t, old.DefaultName), AddDefaultText(t, old), 35));
                if (!string.IsNullOrEmpty(c.DefaultDefinition))
                    list.Add(S(AddDefaultText(s, c), string.IsNullOrEmpty(c.DefaultName) ? "" : DropConstraintText(s, c.DefaultName), 35));
            }
        }

        var tIdx = tt.Indexes.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        var sIdx = st.Indexes.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var idx in st.Indexes)
        {
            if (!tIdx.TryGetValue(idx.Name, out var old))
            {
                list.Add(S(CreateIndexText(s, idx), DropIndexText(s, idx), 40));
            }
            else if (!string.Equals(idx.Signature(), old.Signature(), StringComparison.Ordinal))
            {
                list.Add(S(DropIndexText(t, old), CreateIndexText(t, old), 40));
                list.Add(S(CreateIndexText(s, idx), DropIndexText(s, idx), 40));
            }
        }
        foreach (var idx in tt.Indexes.Where(i => !sIdx.ContainsKey(i.Name)))
        {
            list.Add(S("-- تحذير: الـ index " + idx.Name + " موجود في الهدف فقط وسيتم حذفه", "", 40, warning: true));
            list.Add(S(DropIndexText(t, idx), CreateIndexText(t, idx), 40));
        }

        var tFk = tt.ForeignKeys.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        var sFk = st.ForeignKeys.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var fk in st.ForeignKeys)
        {
            if (!tFk.TryGetValue(fk.Name, out var old))
            {
                list.Add(S(CreateForeignKeyText(s, fk), DropConstraintText(s, fk.Name), 50));
            }
            else if (!string.Equals(fk.Signature(), old.Signature(), StringComparison.Ordinal))
            {
                list.Add(S(DropConstraintText(t, old.Name), CreateForeignKeyText(t, old), 50));
                list.Add(S(CreateForeignKeyText(s, fk), DropConstraintText(s, fk.Name), 50));
            }
        }
        foreach (var fk in tt.ForeignKeys.Where(f => !sFk.ContainsKey(f.Name)))
        {
            list.Add(S("-- تحذير: الـ foreign key " + fk.Name + " موجود في الهدف فقط وسيتم حذفه", "", 50, warning: true));
            list.Add(S(DropConstraintText(t, fk.Name), CreateForeignKeyText(t, fk), 50));
        }

        var tCk = tt.Checks.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        var sCk = st.Checks.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var ck in st.Checks)
        {
            if (!tCk.TryGetValue(ck.Name, out var old))
            {
                list.Add(S(CreateCheckText(s, ck), DropConstraintText(s, ck.Name), 55));
            }
            else if (!string.Equals(ck.Signature(), old.Signature(), StringComparison.Ordinal))
            {
                list.Add(S(DropConstraintText(t, old.Name), CreateCheckText(t, old), 55));
                list.Add(S(CreateCheckText(s, ck), DropConstraintText(s, ck.Name), 55));
            }
        }
        foreach (var ck in tt.Checks.Where(c => !sCk.ContainsKey(c.Name)))
        {
            list.Add(S("-- تحذير: الـ check constraint " + ck.Name + " موجود في الهدف فقط وسيتم حذفه", "", 55, warning: true));
            list.Add(S(DropConstraintText(t, ck.Name), CreateCheckText(t, ck), 55));
        }
    }

    private void BuildModule(DiffEntry e, List<ScriptStatement> list)
    {
        if (e.Status == DiffStatus.OnlyInSource && e.Source != null)
        {
            var s = e.Source;
            if (string.IsNullOrEmpty(s.ModuleDefinition))
            {
                list.Add(S("-- تحذير: " + s.FullName + " مشفّر (encrypted) ولا يمكن توليد سكربت له", "", 90, warning: true));
                return;
            }
            AddSetStatements(s, list);
            list.Add(S(s.ModuleDefinition, DropModuleText(s), 90));
            AddResetStatements(s, list);
            return;
        }

        if (e.Status == DiffStatus.OnlyInTarget && e.Target != null)
        {
            var t = e.Target;
            list.Add(S("-- تحذير: " + t.FullName + " موجود في الهدف فقط وسيتم حذفه", "", 180, warning: true));
            list.Add(S(DropModuleText(t), string.IsNullOrEmpty(t.ModuleDefinition) ? "" : UndoModuleText(t, recreate: true), 180));
            return;
        }

        if (e.Source == null || e.Target == null) return;
        var src = e.Source;
        var tgt = e.Target;
        if (string.IsNullOrEmpty(src.ModuleDefinition) || string.IsNullOrEmpty(tgt.ModuleDefinition))
        {
            list.Add(S("-- تحذير: " + src.FullName + " مشفّر (encrypted) ولا يمكن مقارنة الكود أو توليد ALTER له", "", 90, warning: true));
            return;
        }
        AddSetStatements(src, list);
        list.Add(S(SqlText.ToAlterScript(src.ModuleDefinition), UndoModuleText(tgt), 90, oldText: tgt.ModuleDefinition));
        AddResetStatements(src, list);
    }

    /// <summary>Undo text for a module: put the target's own SET options back, then its body.</summary>
    private static string UndoModuleText(DbObject o, bool recreate = false)
    {
        if (string.IsNullOrEmpty(o.ModuleDefinition)) return "";
        var parts = new List<string>();
        if (!o.UsesAnsiNulls) parts.Add("SET ANSI_NULLS OFF");
        if (!o.UsesQuotedIdentifier) parts.Add("SET QUOTED_IDENTIFIER OFF");
        parts.Add(recreate ? o.ModuleDefinition : SqlText.ToAlterScript(o.ModuleDefinition));
        if (!o.UsesAnsiNulls) parts.Add("SET ANSI_NULLS ON");
        if (!o.UsesQuotedIdentifier) parts.Add("SET QUOTED_IDENTIFIER ON");
        return string.Join("\nGO\n", parts);
    }

    private void AddSetStatements(DbObject o, List<ScriptStatement> list)
    {
        if (!o.UsesAnsiNulls) list.Add(S("SET ANSI_NULLS OFF", "", 85));
        if (!o.UsesQuotedIdentifier) list.Add(S("SET QUOTED_IDENTIFIER OFF", "", 85));
    }

    private void AddResetStatements(DbObject o, List<ScriptStatement> list)
    {
        if (!o.UsesAnsiNulls) list.Add(S("SET ANSI_NULLS ON", "", 91));
        if (!o.UsesQuotedIdentifier) list.Add(S("SET QUOTED_IDENTIFIER ON", "", 91));
    }

    private static ScriptStatement S(string text, string undo, int order, bool warning = false, string oldText = "")
    {
        return new ScriptStatement { Text = text, UndoText = undo, Order = order, IsWarning = warning, OldText = oldText };
    }

    // ---------- DDL text ----------

    public static string Q(string name) => "[" + (name ?? "").Replace("]", "]]") + "]";

    private static string TRef(DbObject o) => Q(o.Schema) + "." + Q(o.Name);

    private static string DefaultConstraintName(ColumnInfo c)
    {
        if (!string.IsNullOrEmpty(c.DefaultName)) return c.DefaultName;
        var baseName = "DF_" + c.Name;
        return baseName.Length > 120 ? baseName.Substring(0, 120) : baseName;
    }

    public static string ColumnDefinition(ColumnInfo c)
    {
        var sb = new StringBuilder();
        sb.Append(Q(c.Name)).Append(' ').Append(c.TypeDeclaration);
        if (c.IsComputed)
        {
            sb.Append(" AS ").Append(c.ComputedDefinition);
            if (c.IsPersisted) sb.Append(" PERSISTED");
            return sb.ToString();
        }
        if (c.IsIdentity)
        {
            var seed = string.IsNullOrEmpty(c.IdentitySeed) ? "1" : c.IdentitySeed;
            var inc = string.IsNullOrEmpty(c.IdentityIncrement) ? "1" : c.IdentityIncrement;
            sb.Append(" IDENTITY(").Append(seed).Append(',').Append(inc).Append(')');
        }
        sb.Append(c.IsNullable ? " NULL" : " NOT NULL");
        if (!string.IsNullOrEmpty(c.DefaultDefinition))
            sb.Append(" CONSTRAINT ").Append(Q(DefaultConstraintName(c))).Append(" DEFAULT ").Append(c.DefaultDefinition);
        return sb.ToString();
    }

    public static string CreateTableText(DbObject o)
    {
        var sb = new StringBuilder();
        sb.Append("CREATE TABLE ").Append(TRef(o)).AppendLine(" (");
        var parts = new List<string>();
        foreach (var c in o.Table.Columns) parts.Add("    " + ColumnDefinition(c));
        var pk = o.Table.Indexes.FirstOrDefault(i => i.IsPrimaryKey);
        if (pk != null) parts.Add("    CONSTRAINT " + Q(pk.Name) + " " + KeyConstraintBody(pk));
        sb.Append(string.Join("," + Environment.NewLine, parts));
        sb.AppendLine();
        sb.Append(")");
        return sb.ToString();
    }

    private static string KeyConstraintBody(IndexInfo idx)
    {
        var keys = string.Join(", ", idx.KeyColumns.Select(c => Q(c.Name) + (c.Descending ? " DESC" : " ASC")));
        if (idx.IsPrimaryKey) return "PRIMARY KEY " + (idx.IsClustered ? "CLUSTERED" : "NONCLUSTERED") + " (" + keys + ")";
        return "UNIQUE " + (idx.IsClustered ? "CLUSTERED" : "NONCLUSTERED") + " (" + keys + ")";
    }

    public static string CreateIndexText(DbObject o, IndexInfo idx)
    {
        if (idx.IsPrimaryKey || idx.IsUniqueConstraint)
            return "ALTER TABLE " + TRef(o) + " ADD CONSTRAINT " + Q(idx.Name) + " " + KeyConstraintBody(idx);
        var sb = new StringBuilder();
        sb.Append("CREATE ").Append(idx.IsUnique ? "UNIQUE " : "").Append(idx.IsClustered ? "CLUSTERED " : "NONCLUSTERED ");
        sb.Append("INDEX ").Append(Q(idx.Name)).Append(" ON ").Append(TRef(o)).Append(" (");
        sb.Append(string.Join(", ", idx.KeyColumns.Select(c => Q(c.Name) + (c.Descending ? " DESC" : " ASC"))));
        sb.Append(')');
        if (idx.IncludedColumns.Count > 0)
            sb.Append(" INCLUDE (").Append(string.Join(", ", idx.IncludedColumns.Select(Q))).Append(')');
        if (!string.IsNullOrWhiteSpace(idx.FilterDefinition))
            sb.Append(" WHERE ").Append(idx.FilterDefinition);
        return sb.ToString();
    }

    public static string DropIndexText(DbObject o, IndexInfo idx)
    {
        if (idx.IsPrimaryKey || idx.IsUniqueConstraint)
            return "ALTER TABLE " + TRef(o) + " DROP CONSTRAINT " + Q(idx.Name);
        return "DROP INDEX " + Q(idx.Name) + " ON " + TRef(o);
    }

    public static string CreateForeignKeyText(DbObject o, ForeignKeyInfo fk)
    {
        var sb = new StringBuilder();
        sb.Append("ALTER TABLE ").Append(TRef(o)).Append(" WITH CHECK ADD CONSTRAINT ").Append(Q(fk.Name));
        sb.Append(" FOREIGN KEY (").Append(string.Join(", ", fk.Columns.Select(Q))).Append(')');
        sb.Append(" REFERENCES ").Append(Q(fk.ReferencedSchema)).Append('.').Append(Q(fk.ReferencedTable));
        sb.Append(" (").Append(string.Join(", ", fk.ReferencedColumns.Select(Q))).Append(')');
        var del = ActionText(fk.DeleteAction);
        var upd = ActionText(fk.UpdateAction);
        if (del != "NO ACTION") sb.Append(" ON DELETE ").Append(del);
        if (upd != "NO ACTION") sb.Append(" ON UPDATE ").Append(upd);
        return sb.ToString();
    }

    private static string ActionText(string action) => (action ?? "NO_ACTION").Replace('_', ' ');

    public static string CreateCheckText(DbObject o, CheckInfo ck)
    {
        return "ALTER TABLE " + TRef(o) + " WITH CHECK ADD CONSTRAINT " + Q(ck.Name) + " CHECK " + ck.Definition;
    }

    public static string DropConstraintText(DbObject o, string constraintName)
    {
        return "ALTER TABLE " + TRef(o) + " DROP CONSTRAINT " + Q(constraintName);
    }

    public static string AddColumnText(DbObject o, ColumnInfo c)
    {
        return "ALTER TABLE " + TRef(o) + " ADD " + ColumnDefinition(c);
    }

    public static string DropColumnText(DbObject o, string columnName)
    {
        return "ALTER TABLE " + TRef(o) + " DROP COLUMN " + Q(columnName);
    }

    public static string AlterColumnText(DbObject o, ColumnInfo c)
    {
        return "ALTER TABLE " + TRef(o) + " ALTER COLUMN " + Q(c.Name) + " " + c.TypeDeclaration + (c.IsNullable ? " NULL" : " NOT NULL");
    }

    public static string AddDefaultText(DbObject o, ColumnInfo c)
    {
        return "ALTER TABLE " + TRef(o) + " ADD CONSTRAINT " + Q(DefaultConstraintName(c)) + " DEFAULT " + c.DefaultDefinition + " FOR " + Q(c.Name);
    }

    public static string DropTableText(DbObject o) => "DROP TABLE " + TRef(o);

    public static string DropModuleText(DbObject o)
    {
        var keyword = o.Kind switch
        {
            ObjectKind.View => "VIEW",
            ObjectKind.Function => "FUNCTION",
            ObjectKind.StoredProcedure => "PROCEDURE",
            ObjectKind.Trigger => "TRIGGER",
            _ => "OBJECT"
        };
        return "DROP " + keyword + " " + TRef(o);
    }

    public static string RecreateTableText(DbObject o)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CreateTableText(o) + ";");
        foreach (var idx in o.Table.Indexes.Where(i => !i.IsPrimaryKey && !i.IsUniqueConstraint))
            sb.AppendLine(CreateIndexText(o, idx) + ";");
        foreach (var fk in o.Table.ForeignKeys)
            sb.AppendLine(CreateForeignKeyText(o, fk) + ";");
        foreach (var ck in o.Table.Checks)
            sb.AppendLine(CreateCheckText(o, ck) + ";");
        return sb.ToString().TrimEnd();
    }

    private sealed class Block
    {
        public int Order { get; set; }
        public DiffEntry Entry { get; set; } = null!;
        public List<ScriptStatement> Statements { get; set; } = new();
        public string Action { get; set; } = "";
    }
}
