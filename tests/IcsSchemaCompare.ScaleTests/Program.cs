using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IcsSchemaCompare.Core;

namespace IcsSchemaCompare.ScaleTests;

internal static class Program
{
    private static readonly List<(string Name, bool Ok, string Detail)> Results = new();
    private static readonly StringBuilder Report = new();
    private static readonly Dictionary<string, object?> Evidence = new();

    private static void Record(string name, bool ok, string detail)
    {
        Results.Add((name, ok, detail));
        var line = (ok ? "PASS  " : "FAIL  ") + name + " :: " + detail;
        Console.WriteLine(line);
        Report.AppendLine(line);
    }

    private static string Env(string key, string fallback = "")
    {
        var v = Environment.GetEnvironmentVariable(key);
        return string.IsNullOrWhiteSpace(v) ? fallback : v;
    }

    private static ConnectionSettings Cs(string db) => new()
    {
        Server = Env("ICS_SQL_SERVER", "127.0.0.1,1433"),
        Database = db,
        IntegratedSecurity = false,
        UserName = Env("ICS_SQL_USER", "sa"),
        Password = Env("ICS_SQL_PASSWORD"),
        Encrypt = false,
        TrustServerCertificate = true,
        ConnectTimeoutSeconds = 120
    };

    private static async Task<int> Main()
    {


        var section = Env("ICS_SCALE_SECTION", "all").ToLowerInvariant();
        var reader = new SchemaReader();
        var comparer = new SchemaComparer();
        var builder = new ScriptBuilder();
        var executor = new ScriptExecutor();
        var ct = CancellationToken.None;

        if (section == "failures")
        {
            await RunFailureProbes(reader, executor, ct);
            var failedProbes = Results.Count(r => !r.Ok);
            Report.AppendLine();
            Report.AppendLine(failedProbes == 0 ? "ALL FAILURE PROBES PASSED (" + Results.Count + ")" : failedProbes + " PROBE(S) FAILED");
            File.WriteAllText(Path.Combine(Environment.CurrentDirectory, "failure-report.txt"), Report.ToString());
            Console.WriteLine(Report.ToString());
            return failedProbes == 0 ? 0 : 1;
        }

        var manifestPath = Env("ICS_MANIFEST", "manifest.json");
        using var manifestDoc = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var manifest = manifestDoc.RootElement;
        var expected = manifest.GetProperty("expected").EnumerateArray()
            .Select(e => (Kind: e.GetProperty("kind").GetString()!, Name: e.GetProperty("name").GetString()!,
                          Status: e.GetProperty("status").GetString()!)).ToList();
        var expectedCounts = manifest.GetProperty("counts").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetInt32(), StringComparer.OrdinalIgnoreCase);
        var expectedTotal = manifest.GetProperty("total").GetInt32();

        // ---------------- read both sides ----------------
        var swSrc = Stopwatch.StartNew();
        var src = await reader.ReadAsync(Cs("ICSTEST_SRC"), null, ct);
        swSrc.Stop();
        var swTgt = Stopwatch.StartNew();
        var tgt = await reader.ReadAsync(Cs("ICSTEST_TGT"), null, ct);
        swTgt.Stop();
        var swIdent = Stopwatch.StartNew();
        var ident = await reader.ReadAsync(Cs("ICSTEST_IDENT"), null, ct);
        swIdent.Stop();

        var procCount = src.Objects.Count(o => o.Kind == ObjectKind.StoredProcedure);
        Record("read. source schema", src.Objects.Count > 0,
            $"{src.Objects.Count} objects ({procCount} procedures) in {swSrc.ElapsedMilliseconds} ms");
        Record("read. target schema", tgt.Objects.Count > 0,
            $"{tgt.Objects.Count} objects in {swTgt.ElapsedMilliseconds} ms");

        // ---------------- 1. identical schemas -> zero differences ----------------
        var idDiff = comparer.Compare(src, ident);
        var idDetails = idDiff.Entries.Where(e => e.Status != DiffStatus.Same).Take(8)
            .Select(e => e.KindText + " " + e.FullName + " [" + e.Status + "] " + string.Join("; ", e.Details)).ToList();
        Record("1. identical schema, reformatted text -> zero differences",
            idDiff.ChangedCount == 0,
            idDiff.ChangedCount == 0
                ? $"{idDiff.Entries.Count} objects compared, 0 differences (whitespace, comments, keyword case and CREATE-vs-ALTER text all ignored)"
                : idDiff.ChangedCount + " unexpected differences: " + string.Join(" | ", idDetails));

        // ---------------- compare source vs target ----------------
        var swCmp = Stopwatch.StartNew();
        var diff = comparer.Compare(src, tgt);
        swCmp.Stop();
        var compareTotalMs = swSrc.ElapsedMilliseconds + swTgt.ElapsedMilliseconds + swCmp.ElapsedMilliseconds;

        // ---------------- 2. counts agree everywhere ----------------
        var kindNames = new[] { "Schema", "Table", "View", "StoredProcedure", "Function", "Trigger", "Synonym" };
        var countProblems = new List<string>();
        var countLines = new List<string>();
        foreach (var k in kindNames)
        {
            var kind = Enum.Parse<ObjectKind>(k);
            var actual = diff.CountByKind(kind);
            expectedCounts.TryGetValue(k, out var want);
            countLines.Add(k + "=" + actual + "/" + want);
            if (actual != want) countProblems.Add(k + " expected " + want + " got " + actual);
        }
        var sumOfKinds = kindNames.Sum(k => diff.CountByKind(Enum.Parse<ObjectKind>(k)));
        if (sumOfKinds != diff.ChangedCount) countProblems.Add("sum of kinds " + sumOfKinds + " != ChangedCount " + diff.ChangedCount);
        if (diff.ChangedCount != expectedTotal) countProblems.Add("total expected " + expectedTotal + " got " + diff.ChangedCount);

        var missing = new List<string>();
        foreach (var e in expected)
        {
            var kind = Enum.Parse<ObjectKind>(e.Kind);
            var parts = e.Name.Split('.', 2);
            var entry = diff.Entries.FirstOrDefault(x => x.Kind == kind &&
                string.Equals(x.FullName, e.Name, StringComparison.OrdinalIgnoreCase));
            if (entry == null) { missing.Add(e.Kind + " " + e.Name + " (not reported)"); continue; }
            var wantStatus = Enum.Parse<DiffStatus>(e.Status);
            if (entry.Status != wantStatus) missing.Add(e.Kind + " " + e.Name + " status " + entry.Status + " != " + wantStatus);
        }
        string KindLabel(string k) => k == "StoredProcedure" ? "Stored Procedure" : k;
        var unexpected = diff.Entries.Where(x => x.Status != DiffStatus.Same).Select(x => x.KindText + " " + x.FullName)
            .Where(n => !expected.Any(e => string.Equals(KindLabel(e.Kind) + " " + e.Name, n, StringComparison.OrdinalIgnoreCase))).ToList();
        if (missing.Count > 0) countProblems.Add("missing/wrong: " + string.Join(" | ", missing.Take(6)));
        if (unexpected.Count > 0) countProblems.Add("unexpected diffs: " + string.Join(" | ", unexpected.Take(6)));

        Record("2. change counts agree with the expected manifest (tree / legend / list header all read this number)",
            countProblems.Count == 0,
            countProblems.Count == 0
                ? string.Join(", ", countLines) + " · total " + diff.ChangedCount + " changed objects"
                : string.Join(" || ", countProblems));

        var plan = builder.Build(diff, null);
        var forward = plan.Statements.Where(s => !s.IsSeparator && !s.IsWarning).ToList();
        var scriptText = plan.BuildText(true);
        var scriptPath = Path.Combine(Environment.CurrentDirectory, "sync-script.sql");
        File.WriteAllText(scriptPath, scriptText);
        Record("2b. one script block per changed object",
            plan.ObjectCount == diff.ChangedCount,
            plan.ObjectCount + " blocks for " + diff.ChangedCount + " changed objects, " + forward.Count + " executable statements");

        // ---------------- 4a. undo script written before anything runs ----------------
        var undoPath = ScriptExecutor.WriteUndoScript(plan);
        var undoText = File.ReadAllText(undoPath);
        File.Copy(undoPath, Path.Combine(Environment.CurrentDirectory, "undo-script.sql"), true);
        // the variant adds C9 to the target, so the sync drops it and the undo has to put it back
        var undoLooksRight = undoText.Contains("ADD [C9]") && scriptText.Contains("DROP COLUMN [C9]");
        var undoHead = string.Join(" / ", undoText.Split('\n').Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith("--")).Take(2));
        var undoShapes = "DROP COLUMN=" + Regex.Matches(undoText, "DROP COLUMN").Count + " ADD=" + Regex.Matches(undoText, "ADD ").Count
                       + " CREATE=" + Regex.Matches(undoText, "(?m)^CREATE ").Count + " ALTER=" + Regex.Matches(undoText, "(?m)^ALTER ").Count;
        Record("4a. undo script written to disk before the run and it really reverts",
            File.Exists(undoPath) && undoText.Length > 1000 && undoLooksRight,
            $"{undoPath} ({undoText.Length} chars) · drops the added column back out: {undoLooksRight} · first statements: {undoHead} · {undoShapes}");

        // ---------------- 6. compatibility + edge cases (script side) ----------------
        var forbidden = new (string Pattern, string Label)[]
        {
            (@"\bOFFSET\b[\s\S]{0,80}?\bFETCH\b", "OFFSET/FETCH"),
            (@"\bCREATE\s+OR\s+ALTER\b", "CREATE OR ALTER"),
            (@"\bIIF\s*\(", "IIF()"),
            (@"\bCONCAT\s*\(", "CONCAT()"),
            (@"\bTRY_CONVERT\s*\(", "TRY_CONVERT()"),
            (@"\bSTRING_AGG\s*\(", "STRING_AGG()"),
            (@"sys\.sequences", "sys.sequences")
        };
        var hits = forbidden.Where(f => Regex.IsMatch(scriptText, f.Pattern, RegexOptions.IgnoreCase)).Select(f => f.Label).ToList();
        var bracketed = new[] { "[SP With Space]", "[SP.Dotted.Name]", "[SP_عربي]", "[SP_Brack]]et]" };
        var notBracketed = bracketed.Where(b => !scriptText.Contains(b)).ToList();
        Record("6a. generated script is SQL Server 2008 compatible and quotes hard names",
            hits.Count == 0 && notBracketed.Count == 0,
            (hits.Count == 0 ? "no 2012+ syntax" : "forbidden syntax: " + string.Join(", ", hits))
            + " · " + (notBracketed.Count == 0 ? "spaces/dots/Arabic/] all bracketed correctly"
                                              : "not bracketed: " + string.Join(", ", notBracketed)));

        var qiEntry = diff.Entries.FirstOrDefault(e => e.FullName == "dbo.SP_QI_ONLY");
        var encEntry = diff.Entries.FirstOrDefault(e => e.FullName == "dbo.SP_ENCRYPTED");
        var edgeProblems = new List<string>();
        if (src.CompatibilityLevel != 100) edgeProblems.Add("source compat " + src.CompatibilityLevel);
        if (tgt.CompatibilityLevel != 100) edgeProblems.Add("target compat " + tgt.CompatibilityLevel);
        if (qiEntry == null || qiEntry.Status != DiffStatus.Different) edgeProblems.Add("QUOTED_IDENTIFIER-only change not detected");
        if (encEntry != null && encEntry.Status != DiffStatus.Same) edgeProblems.Add("encrypted module reported as a change");
        if (!diff.Entries.Any(e => e.FullName == "dbo.SP_LONG" && e.Status == DiffStatus.Different)) edgeProblems.Add("long procedure not detected");
        if (!diff.Entries.Any(e => e.Kind == ObjectKind.Synonym)) edgeProblems.Add("no synonym change");
        Record("6b. compat level 100, encrypted module, QUOTED_IDENTIFIER-only change, long proc, synonyms",
            edgeProblems.Count == 0,
            edgeProblems.Count == 0
                ? $"compat {src.CompatibilityLevel}/{tgt.CompatibilityLevel} · QI-only change detected ({string.Join(", ", qiEntry!.Details)}) · encrypted module left alone · 600-statement procedure compared · synonyms detected"
                : string.Join(" || ", edgeProblems));

        // ---------------- 3. apply then re-compare ----------------
        var swRun = Stopwatch.StartNew();
        var runResults = await executor.ExecuteAsync(Cs("ICSTEST_TGT"), forward, null, ct);
        swRun.Stop();
        var runFailed = runResults.Where(r => !r.Success).ToList();
        Record("3a. sync script ran on the target",
            runFailed.Count == 0,
            $"{runResults.Count} statements in {swRun.ElapsedMilliseconds} ms, {runFailed.Count} failed"
            + (runFailed.Count > 0 ? ": " + string.Join(" | ", runFailed.Take(4).Select(r => r.ObjectLabel + " -> " + r.Error)) : ""));

        var tgtAfter = await reader.ReadAsync(Cs("ICSTEST_TGT"), null, ct);
        var afterDiff = comparer.Compare(src, tgtAfter);
        Record("3b. re-compare after the sync",
            afterDiff.ChangedCount == 0,
            afterDiff.ChangedCount == 0
                ? "0 differences left"
                : afterDiff.ChangedCount + " left: " + string.Join(" | ", afterDiff.Entries.Where(e => e.Status != DiffStatus.Same)
                    .Take(6).Select(e => e.KindText + " " + e.FullName + " " + string.Join("; ", e.Details))));

        // ---------------- 4b. undo restores the exact previous state ----------------
        var undoStatements = plan.UndoStatements();
        var undoResults = await executor.ExecuteAsync(Cs("ICSTEST_TGT"), undoStatements, null, ct);
        var undoFailed = undoResults.Where(r => !r.Success).ToList();
        var tgtUndone = await reader.ReadAsync(Cs("ICSTEST_TGT"), null, ct);
        var backToStart = comparer.Compare(tgt, tgtUndone);          // target against its own pre-sync self
        var backToSource = comparer.Compare(src, tgtUndone);         // the original difference set returns
        Record("4b. undo script restores the exact previous state",
            undoFailed.Count == 0 && backToStart.ChangedCount == 0 && backToSource.ChangedCount == expectedTotal,
            $"{undoResults.Count} statements, {undoFailed.Count} failed · target vs pre-sync self: {backToStart.ChangedCount} differences · vs source: {backToSource.ChangedCount} (expected {expectedTotal})"
            + (undoFailed.Count > 0 ? ": " + string.Join(" | ", undoFailed.Take(4).Select(r => r.ObjectLabel + " -> " + r.Error)) : "")
            + (backToStart.ChangedCount > 0 ? " · still different: " + string.Join(" | ", backToStart.Entries.Where(e => e.Status != DiffStatus.Same).Take(4).Select(e => e.KindText + " " + e.FullName + " " + string.Join(";", e.Details))) : ""));

        // ---------------- 5. a failure mid-run does not stop the rest ----------------
        var failList = new List<ScriptStatement>(forward);
        var injectAt = Math.Min(failList.Count / 2, failList.Count - 2);
        failList.Insert(injectAt, new ScriptStatement
        {
            Text = "ALTER TABLE [1].[T000] ADD [C1] int NULL",   // C1 already exists -> SQL error 2705
            ObjectLabel = "Stored Procedure dbo.SP_FAIL_INJECTED",
            ObjectKindLabel = "Stored Procedure"
        });
        var failRun = await executor.ExecuteAsync(Cs("ICSTEST_TGT"), failList, null, ct);
        var failures = failRun.Where(r => !r.Success).ToList();
        var continuedAfter = failRun.Skip(injectAt + 1).Count(r => r.Success);
        var namedObject = failures.Count == 1 && failures[0].ObjectLabel.Contains("SP_FAIL_INJECTED");
        var namedError = failures.Count == 1 && failures[0].Error.Length > 10;
        Record("5. a failing object does not stop the run, and the report names it",
            failures.Count == 1 && namedObject && namedError && continuedAfter > 0 && failRun.Count == failList.Count,
            $"{failRun.Count} statements attempted, {failures.Count} failed, {continuedAfter} ran after the failure"
            + (failures.Count == 1 ? " · report row: " + failures[0].ObjectLabel + " -> " + failures[0].Error.Split('\n')[0] : ""));

        // clean up so the database can be inspected afterwards
        await executor.ExecuteAsync(Cs("ICSTEST_TGT"), plan.UndoStatements(), null, ct);

        // ---------------- 7. timing ----------------
        var perProc = procCount > 0 ? (double)compareTotalMs / procCount : 0;
        Record("7. time for the full compare at real scale",
            compareTotalMs < 180000,
            $"{procCount} procedures / {src.Objects.Count} objects: read source {swSrc.ElapsedMilliseconds} ms + read target {swTgt.ElapsedMilliseconds} ms + compare {swCmp.ElapsedMilliseconds} ms = {compareTotalMs} ms ({perProc:F1} ms per procedure)");

        Evidence["timing"] = new { srcReadMs = swSrc.ElapsedMilliseconds, tgtReadMs = swTgt.ElapsedMilliseconds, compareMs = swCmp.ElapsedMilliseconds, totalMs = compareTotalMs, procedures = procCount, objects = src.Objects.Count };
        Evidence["counts"] = diff.Entries.Where(e => e.Status != DiffStatus.Same).GroupBy(e => e.KindText).ToDictionary(g => g.Key, g => g.Count());
        Evidence["changed"] = diff.ChangedCount;

        // ---------------- 8. failure probes (own CI job, so a red probe never hides a green compare) ----------------
        if (section is "all" or "failures")
            await RunFailureProbes(reader, executor, ct);

        // ---------------- report ----------------
        var failed = Results.Count(r => !r.Ok);
        Report.AppendLine();
        Report.AppendLine(failed == 0 ? "ALL CHECKS PASSED (" + Results.Count + ")" : failed + " CHECK(S) FAILED");
        File.WriteAllText(Path.Combine(Environment.CurrentDirectory, "scale-report.txt"), Report.ToString());
        File.WriteAllText(Path.Combine(Environment.CurrentDirectory, "scale-report.json"),
            JsonSerializer.Serialize(new { checks = Results.Select(r => new { name = r.Name, passed = r.Ok, detail = r.Detail }), evidence = Evidence, failed },
                new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(Report.ToString());
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// The five connection-failure probes. They run in their own CI job: a probe that is flaky
    /// in a container must never make the eight core checks look broken.
    /// </summary>
    private static async Task RunFailureProbes(SchemaReader reader, ScriptExecutor executor, CancellationToken ct)
    {
    static async Task<(bool Ok, string Detail)> ExpectFailure(string name, Func<Task> work, string mustContain)
    {
        var sw = Stopwatch.StartNew();
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            // never let a hung client hang the whole job: the deadline is part of the check
            var running = Task.Run(work);
            var finished = await Task.WhenAny(running, Task.Delay(TimeSpan.FromSeconds(45), guard.Token));
            if (finished != running)
                return (false, name + ": still waiting after 45 s - the client did not give up on its own");
            await running;
            sw.Stop();
            return (false, name + ": no error was raised at all (" + sw.ElapsedMilliseconds + " ms)");
        }
        catch (Exception ex)
        {
            sw.Stop();
            var described = SqlErrorText.Describe(ex, true);
            var head = described.Split('\n')[0];
            var keepsReason = described.Contains("\n") && described.Split('\n').Length > 1;
            var rightReason = head.Contains(mustContain);
            var quick = sw.ElapsedMilliseconds < 30000;
            var ok = keepsReason && rightReason && quick && head.Length > 10;
            return (ok, name + ": " + head + " · " + sw.ElapsedMilliseconds + " ms · keeps the server's own words: " + keepsReason);
        }
    }

    var badPassword = Cs("ICSTEST_SRC"); badPassword.Password = "definitely-wrong";
    var missingDb = Cs("NO_SUCH_DATABASE_ICS");
    var closedPort = Cs("ICSTEST_SRC"); closedPort.Server = "127.0.0.1,1"; closedPort.ConnectTimeoutSeconds = 5;
    var blackHole = Cs("ICSTEST_SRC"); blackHole.Server = "10.255.255.1,1433"; blackHole.ConnectTimeoutSeconds = 3;

    var r1 = await ExpectFailure("wrong password", () => reader.TestAsync(badPassword, ct), "كلمة المرور");
    var r2 = await ExpectFailure("missing database", () => reader.TestAsync(missingDb, ct), "قاعدة البيانات");
    var r3 = await ExpectFailure("server not reachable", () => reader.ListDatabasesAsync(closedPort, ct), "تعذر الوصول");
    var r4 = await ExpectFailure("server never answers (3 s connect timeout)", () => reader.TestAsync(blackHole, ct), "");
    var r5 = await ExpectFailure("executing a script against a server that is gone",
        () => executor.ExecuteAsync(closedPort, new List<ScriptStatement> { new() { Text = "SELECT 1" } }, null, ct), "تعذر الوصول");

    Record("8a. wrong password", r1.Ok, r1.Detail);
    Record("8b. missing database", r2.Ok, r2.Detail);
    Record("8c. server not reachable", r3.Ok, r3.Detail);
    Record("8d. server that never answers", r4.Ok, r4.Detail);
    Record("8e. execution against a dead server", r5.Ok, r5.Detail);

    }

}
