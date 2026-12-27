using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace IcsSchemaCompare.Core;

public sealed class SchemaReader
{
    private const int CommandTimeout = 600;

    public async Task<SchemaSnapshot> ReadAsync(ConnectionSettings cs, IProgress<string>? progress, CancellationToken ct)
    {
        if (cs.IsEmpty) throw new InvalidOperationException("Connection settings are incomplete.");

        var snapshot = new SchemaSnapshot { ReadAt = DateTime.Now };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        AppLog.Info("Reading schema from " + cs.Caption);

        await using var conn = new SqlConnection(cs.BuildConnectionString());
        await conn.OpenAsync(ct);

        await using (var meta = new SqlCommand(
            "SELECT @@SERVERNAME, DB_NAME(), CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)), " +
            "CAST((SELECT compatibility_level FROM sys.databases WHERE name = DB_NAME()) AS int)", conn))
        {
            meta.CommandTimeout = CommandTimeout;
            await using var r = await meta.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                snapshot.ServerName = r.IsDBNull(0) ? cs.Server : r.GetString(0);
                snapshot.DatabaseName = r.IsDBNull(1) ? cs.Database : r.GetString(1);
                snapshot.ProductVersion = r.IsDBNull(2) ? "" : r.GetString(2);
                snapshot.CompatibilityLevel = r.IsDBNull(3) ? 0 : r.GetInt32(3);
            }
        }

        progress?.Report("قراءة الـ schemas…");
        var schemas = new List<string>();
        await using (var cmd = new SqlCommand(
            "SELECT s.name FROM sys.schemas s WHERE s.schema_id < 16384 AND s.name NOT IN ('sys','INFORMATION_SCHEMA','guest') ORDER BY s.name", conn))
        {
            cmd.CommandTimeout = CommandTimeout;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) schemas.Add(r.GetString(0));
        }
        foreach (var s in schemas)
            snapshot.Objects.Add(new DbObject { Kind = ObjectKind.Schema, Schema = s, Name = s });

        progress?.Report("قراءة الجداول…");
        var tables = new Dictionary<int, DbObject>();
        var tableList = new List<(int ObjectId, DbObject Obj)>();
        await using (var cmd = new SqlCommand(
            "SELECT t.object_id, s.name, t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id ORDER BY s.name, t.name", conn))
        {
            cmd.CommandTimeout = CommandTimeout;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var obj = new DbObject { Kind = ObjectKind.Table, Schema = r.GetString(1), Name = r.GetString(2) };
                tables[r.GetInt32(0)] = obj;
                tableList.Add((r.GetInt32(0), obj));
                snapshot.Objects.Add(obj);
            }
        }

        // columns
        await using (var cmd = new SqlCommand(
            "SELECT c.object_id, c.column_id, c.name, ty.name, c.max_length, c.precision, c.scale, c.is_nullable, " +
            "c.is_identity, c.is_computed, CONVERT(nvarchar(50), ic.seed_value), CONVERT(nvarchar(50), ic.increment_value), " +
            "cc.definition, cc.is_persisted, dc.name, dc.definition " +
            "FROM sys.columns c " +
            "JOIN sys.types ty ON ty.user_type_id = c.user_type_id " +
            "JOIN sys.tables t ON t.object_id = c.object_id " +
            "LEFT JOIN sys.identity_columns ic ON ic.object_id = c.object_id AND ic.column_id = c.column_id " +
            "LEFT JOIN sys.computed_columns cc ON cc.object_id = c.object_id AND cc.column_id = c.column_id " +
            "LEFT JOIN sys.default_constraints dc ON dc.parent_object_id = c.object_id AND dc.parent_column_id = c.column_id " +
            "ORDER BY c.object_id, c.column_id", conn))
        {
            cmd.CommandTimeout = CommandTimeout;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                if (!tables.TryGetValue(r.GetInt32(0), out var obj)) continue;
                var col = new ColumnInfo
                {
                    Ordinal = r.GetInt32(1),
                    Name = r.GetString(2),
                    TypeName = r.GetString(3),
                    IsNullable = r.GetBoolean(7),
                    IsIdentity = r.GetBoolean(8),
                    IsComputed = r.GetBoolean(9),
                    IdentitySeed = r.IsDBNull(10) ? "" : r.GetString(10),
                    IdentityIncrement = r.IsDBNull(11) ? "" : r.GetString(11),
                    ComputedDefinition = r.IsDBNull(12) ? "" : r.GetString(12),
                    IsPersisted = !r.IsDBNull(13) && r.GetBoolean(13),
                    DefaultName = r.IsDBNull(14) ? "" : r.GetString(14),
                    DefaultDefinition = r.IsDBNull(15) ? "" : r.GetString(15)
                };
                col.TypeDeclaration = FormatType(col.TypeName, r.GetInt16(4), r.GetByte(5), r.GetByte(6));
                obj.Table.Columns.Add(col);
            }
        }

        progress?.Report("قراءة الـ indexes…");
        var indexMap = new Dictionary<string, IndexInfo>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = new SqlCommand(
            "SELECT i.object_id, i.index_id, i.name, i.is_unique, i.type, i.has_filter, i.filter_definition, i.is_disabled, " +
            "i.is_primary_key, i.is_unique_constraint " +
            "FROM sys.indexes i JOIN sys.tables t ON t.object_id = i.object_id " +
            "WHERE i.type IN (1,2) AND i.is_hypothetical = 0 AND i.name IS NOT NULL", conn))
        {
            cmd.CommandTimeout = CommandTimeout;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                if (!tables.TryGetValue(r.GetInt32(0), out var obj)) continue;
                var idx = new IndexInfo
                {
                    Name = r.GetString(2),
                    IsUnique = r.GetBoolean(3),
                    IsClustered = Convert.ToInt32(r.GetValue(4)) == 1,
                    FilterDefinition = r.IsDBNull(6) ? "" : r.GetString(6),
                    IsDisabled = r.GetBoolean(7),
                    IsPrimaryKey = r.GetBoolean(8),
                    IsUniqueConstraint = r.GetBoolean(9)
                };
                obj.Table.Indexes.Add(idx);
                indexMap[r.GetInt32(0) + "|" + r.GetInt32(1)] = idx;
            }
        }

        await using (var cmd = new SqlCommand(
            "SELECT ic.object_id, ic.index_id, ic.key_ordinal, ic.is_included_column, ic.is_descending_key, c.name " +
            "FROM sys.index_columns ic " +
            "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
            "JOIN sys.tables t ON t.object_id = ic.object_id " +
            "JOIN sys.indexes i ON i.object_id = ic.object_id AND i.index_id = ic.index_id AND i.type IN (1,2) " +
            "ORDER BY ic.object_id, ic.index_id, ic.is_included_column, ic.key_ordinal", conn))
        {
            cmd.CommandTimeout = CommandTimeout;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var key = r.GetInt32(0) + "|" + r.GetInt32(1);
                if (!indexMap.TryGetValue(key, out var idx)) continue;
                var name = r.GetString(5);
                if (r.GetBoolean(3)) idx.IncludedColumns.Add(name);
                else idx.KeyColumns.Add(new IndexColumn { Name = name, Descending = r.GetBoolean(4) });
            }
        }

        progress?.Report("قراءة الـ foreign keys…");
        var fkMap = new Dictionary<int, ForeignKeyInfo>();
        await using (var cmd = new SqlCommand(
            "SELECT fk.object_id, fk.name, fk.parent_object_id, fk.is_not_trusted, fk.is_disabled, " +
            "fk.delete_referential_action_desc, fk.update_referential_action_desc, rs.name, rt.name " +
            "FROM sys.foreign_keys fk " +
            "JOIN sys.tables rt ON rt.object_id = fk.referenced_object_id " +
            "JOIN sys.schemas rs ON rs.schema_id = rt.schema_id", conn))
        {
            cmd.CommandTimeout = CommandTimeout;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                if (!tables.TryGetValue(r.GetInt32(2), out var obj)) continue;
                var fk = new ForeignKeyInfo
                {
                    Name = r.GetString(1),
                    IsNotTrusted = r.GetBoolean(3),
                    IsDisabled = r.GetBoolean(4),
                    DeleteAction = r.GetString(5),
                    UpdateAction = r.GetString(6),
                    ReferencedSchema = r.GetString(7),
                    ReferencedTable = r.GetString(8)
                };
                obj.Table.ForeignKeys.Add(fk);
                fkMap[r.GetInt32(0)] = fk;
            }
        }

        await using (var cmd = new SqlCommand(
            "SELECT fkc.constraint_object_id, fkc.constraint_column_id, pc.name, rc.name " +
            "FROM sys.foreign_key_columns fkc " +
            "JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id " +
            "JOIN sys.columns rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id " +
            "ORDER BY fkc.constraint_object_id, fkc.constraint_column_id", conn))
        {
            cmd.CommandTimeout = CommandTimeout;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                if (!fkMap.TryGetValue(r.GetInt32(0), out var fk)) continue;
                fk.Columns.Add(r.GetString(2));
                fk.ReferencedColumns.Add(r.GetString(3));
            }
        }

        progress?.Report("قراءة الـ check constraints…");
        await using (var cmd = new SqlCommand(
            "SELECT cc.name, cc.parent_object_id, cc.definition, cc.is_not_trusted, cc.is_disabled " +
            "FROM sys.check_constraints cc", conn))
        {
            cmd.CommandTimeout = CommandTimeout;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                if (!tables.TryGetValue(r.GetInt32(1), out var obj)) continue;
                obj.Table.Checks.Add(new CheckInfo
                {
                    Name = r.GetString(0),
                    Definition = r.GetString(2),
                    IsNotTrusted = r.GetBoolean(3),
                    IsDisabled = r.GetBoolean(4)
                });
            }
        }

        progress?.Report("قراءة الـ views…");
        await ReadModulesAsync(conn, snapshot, ObjectKind.View, "V", "SELECT s.name, o.name, m.definition, m.uses_ansi_nulls, m.uses_quoted_identifier FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id JOIN sys.sql_modules m ON m.object_id = o.object_id WHERE o.type = 'V' ORDER BY s.name, o.name", ct);
        progress?.Report("قراءة الـ functions…");
        await ReadModulesAsync(conn, snapshot, ObjectKind.Function, "FN", "SELECT s.name, o.name, m.definition, m.uses_ansi_nulls, m.uses_quoted_identifier FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id JOIN sys.sql_modules m ON m.object_id = o.object_id WHERE o.type IN ('FN','IF','TF') ORDER BY s.name, o.name", ct);
        progress?.Report("قراءة الـ stored procedures…");
        await ReadModulesAsync(conn, snapshot, ObjectKind.StoredProcedure, "P", "SELECT s.name, o.name, m.definition, m.uses_ansi_nulls, m.uses_quoted_identifier FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id JOIN sys.sql_modules m ON m.object_id = o.object_id WHERE o.type = 'P' ORDER BY s.name, o.name", ct);
        progress?.Report("قراءة الـ synonyms…");
        await using (var cmd = new SqlCommand(
            "SELECT s.name, sy.name, sy.base_object_name FROM sys.synonyms sy " +
            "JOIN sys.schemas s ON s.schema_id = sy.schema_id ORDER BY s.name, sy.name", conn))
        {
            cmd.CommandTimeout = CommandTimeout;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                snapshot.Objects.Add(new DbObject
                {
                    Kind = ObjectKind.Synonym,
                    Schema = r.GetString(0),
                    Name = r.GetString(1),
                    ModuleDefinition = r.IsDBNull(2) ? "" : r.GetString(2)
                });
            }
        }

        progress?.Report("قراءة الـ triggers…");
        await ReadModulesAsync(conn, snapshot, ObjectKind.Trigger, "TR", "SELECT s.name, o.name, m.definition, m.uses_ansi_nulls, m.uses_quoted_identifier FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id JOIN sys.sql_modules m ON m.object_id = o.object_id WHERE o.type = 'TR' ORDER BY s.name, o.name", ct);

        snapshot.Index();
        sw.Stop();
        AppLog.Info("Schema read finished: " + snapshot.Objects.Count + " objects in " + sw.ElapsedMilliseconds + " ms");
        progress?.Report("تمت قراءة " + snapshot.Objects.Count + " object في " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0") + " ثانية");
        return snapshot;
    }

    private static async Task ReadModulesAsync(SqlConnection conn, SchemaSnapshot snapshot, ObjectKind kind, string typeCode, string sql, CancellationToken ct)
    {
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = CommandTimeout };
        await using var r = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct);
        while (await r.ReadAsync(ct))
        {
            // SequentialAccess: columns must be read in ordinal order
            var schema = r.GetString(0);
            var name = r.GetString(1);
            var hasDefinition = !r.IsDBNull(2);
            var definition = hasDefinition ? r.GetString(2) : "";
            var ansiNulls = !r.IsDBNull(3) && r.GetBoolean(3);
            var quotedIdentifier = !r.IsDBNull(4) && r.GetBoolean(4);

            snapshot.Objects.Add(new DbObject
            {
                Kind = kind,
                Schema = schema,
                Name = name,
                ModuleDefinition = definition,
                IsEncrypted = !hasDefinition,
                UsesAnsiNulls = ansiNulls,
                UsesQuotedIdentifier = quotedIdentifier
            });
        }
    }

    public static string FormatType(string typeName, short maxLength, byte precision, byte scale)
    {
        var t = (typeName ?? "").ToLowerInvariant();
        switch (t)
        {
            case "varchar":
            case "char":
            case "varbinary":
            case "binary":
                return t + "(" + (maxLength < 0 ? "max" : maxLength.ToString()) + ")";
            case "nvarchar":
            case "nchar":
                return t + "(" + (maxLength < 0 ? "max" : (maxLength / 2).ToString()) + ")";
            case "decimal":
            case "numeric":
                return t + "(" + precision + "," + scale + ")";
            case "datetime2":
            case "time":
            case "datetimeoffset":
                return scale == 7 ? t : t + "(" + scale + ")";
            case "float":
                return precision == 53 ? "float" : "float(" + precision + ")";
            default:
                return t;
        }
    }

    public async Task<List<string>> ListDatabasesAsync(ConnectionSettings cs, CancellationToken ct)
    {
        var list = new List<string>();
        await using var conn = new SqlConnection(cs.BuildConnectionString("master"));
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(
            "SELECT name FROM sys.databases WHERE database_id > 4 AND HAS_DBACCESS(name) = 1 AND state = 0 ORDER BY name", conn)
        { CommandTimeout = 60 };
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(r.GetString(0));
        return list;
    }

    public async Task<string> TestAsync(ConnectionSettings cs, CancellationToken ct)
    {
        await using var conn = new SqlConnection(cs.BuildConnectionString());
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("SELECT @@VERSION", conn) { CommandTimeout = 30 };
        var v = (string?)await cmd.ExecuteScalarAsync(ct) ?? "";
        var first = v.Split('\n')[0].Trim();
        return first;
    }
}
