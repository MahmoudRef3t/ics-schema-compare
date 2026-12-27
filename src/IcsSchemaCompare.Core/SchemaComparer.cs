using System;
using System.Collections.Generic;
using System.Linq;

namespace IcsSchemaCompare.Core;

public sealed class SchemaComparer
{
    public ComparisonResult Compare(SchemaSnapshot source, SchemaSnapshot target)
    {
        var result = new ComparisonResult
        {
            SourceObjectCount = source.Objects.Count,
            TargetObjectCount = target.Objects.Count
        };

        var keys = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in source.Objects) if (seen.Add(o.Key)) keys.Add(o.Key);
        foreach (var o in target.Objects) if (seen.Add(o.Key)) keys.Add(o.Key);

        foreach (var key in keys)
        {
            var s = source.ByKey.TryGetValue(key, out var so) ? so : null;
            var t = target.ByKey.TryGetValue(key, out var to) ? to : null;
            var entry = new DiffEntry
            {
                Kind = (s ?? t)!.Kind,
                Schema = (s ?? t)!.Schema,
                Name = (s ?? t)!.Name,
                Source = s,
                Target = t
            };

            if (s == null) entry.Status = DiffStatus.OnlyInTarget;
            else if (t == null) entry.Status = DiffStatus.OnlyInSource;
            else if (entry.Kind == ObjectKind.Table) entry.Status = CompareTable(s, t, entry.Details);
            else if (entry.Kind == ObjectKind.Synonym) entry.Status = CompareSynonym(s, t, entry.Details);
            else entry.Status = CompareModule(s, t, entry.Details);

            result.Entries.Add(entry);
        }

        result.Entries = result.Entries
            .OrderBy(e => (int)e.Kind)
            .ThenBy(e => e.Schema, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return result;
    }

    private static DiffStatus CompareSynonym(DbObject s, DbObject t, List<string> details)
    {
        if (!string.Equals(SqlText.Normalize(s.ModuleDefinition), SqlText.Normalize(t.ModuleDefinition), StringComparison.Ordinal))
        {
            details.Add("Synonym target changed: " + t.ModuleDefinition + " -> " + s.ModuleDefinition);
            return DiffStatus.Different;
        }
        return DiffStatus.Same;
    }

    private static DiffStatus CompareModule(DbObject s, DbObject t, List<string> details)
    {
        if (s.IsEncrypted && t.IsEncrypted)
        {
            details.Add("Encrypted on both sides - body cannot be compared, treated as unchanged");
            return DiffStatus.Same;
        }
        if (s.IsEncrypted || t.IsEncrypted)
        {
            details.Add("Encrypted on one side only - the body cannot be compared or scripted");
            return DiffStatus.Different;
        }
        var changed = false;
        if (!string.Equals(SqlText.NormalizeModule(s.ModuleDefinition), SqlText.NormalizeModule(t.ModuleDefinition), StringComparison.Ordinal))
        {
            details.Add("Module body changed");
            changed = true;
        }
        if (s.UsesAnsiNulls != t.UsesAnsiNulls)
        {
            details.Add("SET ANSI_NULLS changed");
            changed = true;
        }
        if (s.UsesQuotedIdentifier != t.UsesQuotedIdentifier)
        {
            details.Add("SET QUOTED_IDENTIFIER changed");
            changed = true;
        }
        return changed ? DiffStatus.Different : DiffStatus.Same;
    }

    private static DiffStatus CompareTable(DbObject s, DbObject t, List<string> details)
    {
        var st = s.Table;
        var tt = t.Table;
        var changed = false;

        var sCols = st.Columns.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var tCols = tt.Columns.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var c in st.Columns)
        {
            if (!tCols.ContainsKey(c.Name))
            {
                details.Add("Column added: " + c.Name + " " + c.TypeDeclaration);
                changed = true;
            }
            else if (!string.Equals(c.Signature(), tCols[c.Name].Signature(), StringComparison.Ordinal))
            {
                details.Add("Column changed: " + c.Name);
                changed = true;
            }
        }
        foreach (var c in tt.Columns)
        {
            if (!sCols.ContainsKey(c.Name))
            {
                details.Add("Column removed: " + c.Name);
                changed = true;
            }
        }

        var sIdx = st.Indexes.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        var tIdx = tt.Indexes.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var i in st.Indexes)
        {
            if (!tIdx.ContainsKey(i.Name)) { details.Add("Index added: " + i.Name); changed = true; }
            else if (!string.Equals(i.Signature(), tIdx[i.Name].Signature(), StringComparison.Ordinal)) { details.Add("Index changed: " + i.Name); changed = true; }
        }
        foreach (var i in tt.Indexes)
        {
            if (!sIdx.ContainsKey(i.Name)) { details.Add("Index removed: " + i.Name); changed = true; }
        }

        var sFk = st.ForeignKeys.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        var tFk = tt.ForeignKeys.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var f in st.ForeignKeys)
        {
            if (!tFk.ContainsKey(f.Name)) { details.Add("Foreign key added: " + f.Name); changed = true; }
            else if (!string.Equals(f.Signature(), tFk[f.Name].Signature(), StringComparison.Ordinal)) { details.Add("Foreign key changed: " + f.Name); changed = true; }
        }
        foreach (var f in tt.ForeignKeys)
        {
            if (!sFk.ContainsKey(f.Name)) { details.Add("Foreign key removed: " + f.Name); changed = true; }
        }

        var sCk = st.Checks.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        var tCk = tt.Checks.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var c in st.Checks)
        {
            if (!tCk.ContainsKey(c.Name)) { details.Add("Check added: " + c.Name); changed = true; }
            else if (!string.Equals(c.Signature(), tCk[c.Name].Signature(), StringComparison.Ordinal)) { details.Add("Check changed: " + c.Name); changed = true; }
        }
        foreach (var c in tt.Checks)
        {
            if (!sCk.ContainsKey(c.Name)) { details.Add("Check removed: " + c.Name); changed = true; }
        }

        return changed ? DiffStatus.Different : DiffStatus.Same;
    }
}
