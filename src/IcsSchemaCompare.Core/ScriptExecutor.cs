using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace IcsSchemaCompare.Core;

public sealed class StatementResult
{
    public int Index { get; set; }
    public string ObjectLabel { get; set; } = "";
    public string StatementText { get; set; } = "";
    public bool Success { get; set; }
    public string Error { get; set; } = "";
    public long DurationMs { get; set; }
    public DateTime At { get; set; } = DateTime.Now;
    public string FirstLine
    {
        get
        {
            if (string.IsNullOrWhiteSpace(StatementText)) return "";
            var lines = StatementText.Replace("\r\n", "\n").Split('\n');
            foreach (var line in lines)
            {
                var t = line.Trim();
                if (t.Length == 0) continue;
                return t.Length > 140 ? t.Substring(0, 140) + "…" : t;
            }
            return "";
        }
    }
}

public sealed class ScriptExecutor
{
    public async Task<List<StatementResult>> ExecuteAsync(
        ConnectionSettings target,
        IReadOnlyList<ScriptStatement> statements,
        IProgress<StatementResult>? progress,
        CancellationToken ct)
    {
        var results = new List<StatementResult>();
        AppLog.Info("Executing " + statements.Count + " statements on " + target.Caption);

        await using var conn = new SqlConnection(target.BuildConnectionString());
        await conn.OpenAsync(ct);

        int index = 0;
        foreach (var st in statements)
        {
            ct.ThrowIfCancellationRequested();
            index++;
            var result = new StatementResult
            {
                Index = index,
                ObjectLabel = st.ObjectLabel,
                StatementText = st.Text
            };
            var sw = Stopwatch.StartNew();
            try
            {
                await using var cmd = new SqlCommand(st.Text, conn) { CommandTimeout = 180 };
                await cmd.ExecuteNonQueryAsync(ct);
                result.Success = true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Error = ex.Message;
                AppLog.Error("Statement " + index + " failed on " + st.ObjectLabel, ex);
            }
            sw.Stop();
            result.DurationMs = sw.ElapsedMilliseconds;
            results.Add(result);
            progress?.Report(result);
        }

        var failed = results.FindAll(r => !r.Success).Count;
        AppLog.Info("Execution finished: " + (results.Count - failed) + " ok, " + failed + " failed");
        return results;
    }

    /// <summary>Writes the undo script to disk before anything is executed.</summary>
    public static string WriteUndoScript(ScriptPlan plan)
    {
        AppPaths.EnsureAll();
        var path = Path.Combine(AppPaths.UndoDirectory, "undo-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".sql");
        var undoPlan = new ScriptPlan { Statements = plan.UndoStatements() };
        var text = "-- ICS Schema Compare - Undo Script" + Environment.NewLine +
                   "-- Generated: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine +
                   "-- Run this on the TARGET database to revert the sync." + Environment.NewLine +
                   "-- Every change below is the reverse of the sync, in reverse order." + Environment.NewLine +
                   Environment.NewLine +
                   undoPlan.BuildText(true);
        File.WriteAllText(path, text);
        AppLog.Info("Undo script written: " + path);
        return path;
    }
}
