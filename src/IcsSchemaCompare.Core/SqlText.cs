using System;
using System.Collections.Generic;
using System.Text;

namespace IcsSchemaCompare.Core;

public enum SqlTokenKind
{
    Word,
    QuotedIdentifier,
    StringLiteral,
    Number,
    Variable,
    Punctuation
}

public sealed class SqlToken
{
    public SqlTokenKind Kind { get; init; }
    public string Text { get; init; } = "";
    public override string ToString() => Text;
}

/// <summary>
/// Tokenizer + normalizer used for schema comparison.
/// Comparison is token based so that whitespace, line breaks, indentation,
/// comments, keyword casing and identifier bracketing never count as a difference.
/// String literal contents stay case sensitive.
/// </summary>
public static class SqlText
{
    public static List<SqlToken> Tokenize(string? sql)
    {
        var tokens = new List<SqlToken>();
        if (string.IsNullOrEmpty(sql)) return tokens;
        int i = 0;
        int n = sql.Length;
        while (i < n)
        {
            char c = sql[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }

            // line comment
            if (c == '-' && i + 1 < n && sql[i + 1] == '-')
            {
                while (i < n && sql[i] != '\n') i++;
                continue;
            }

            // block comment
            if (c == '/' && i + 1 < n && sql[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(sql[i] == '*' && sql[i + 1] == '/')) i++;
                i = Math.Min(n, i + 2);
                continue;
            }

            // string literal
            if (c == '\'')
            {
                var sb = new StringBuilder();
                sb.Append('\'');
                i++;
                while (i < n)
                {
                    char d = sql[i];
                    if (d == '\'')
                    {
                        if (i + 1 < n && sql[i + 1] == '\'')
                        {
                            sb.Append("''");
                            i += 2;
                            continue;
                        }
                        sb.Append('\'');
                        i++;
                        break;
                    }
                    sb.Append(d);
                    i++;
                }
                tokens.Add(new SqlToken { Kind = SqlTokenKind.StringLiteral, Text = sb.ToString() });
                continue;
            }

            // bracketed identifier
            if (c == '[')
            {
                var sb = new StringBuilder();
                i++;
                while (i < n)
                {
                    char d = sql[i];
                    if (d == ']')
                    {
                        if (i + 1 < n && sql[i + 1] == ']') { sb.Append(']'); i += 2; continue; }
                        i++;
                        break;
                    }
                    sb.Append(d);
                    i++;
                }
                tokens.Add(new SqlToken { Kind = SqlTokenKind.QuotedIdentifier, Text = "[" + sb.ToString().ToUpperInvariant() + "]" });
                continue;
            }

            // double quoted identifier
            if (c == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (i < n)
                {
                    char d = sql[i];
                    if (d == '"')
                    {
                        if (i + 1 < n && sql[i + 1] == '"') { sb.Append('"'); i += 2; continue; }
                        i++;
                        break;
                    }
                    sb.Append(d);
                    i++;
                }
                tokens.Add(new SqlToken { Kind = SqlTokenKind.QuotedIdentifier, Text = "[" + sb.ToString().ToUpperInvariant() + "]" });
                continue;
            }

            // variable / temp object
            if ((c == '@' || c == '#') && i + 1 < n)
            {
                int start = i;
                i++;
                while (i < n && (char.IsLetterOrDigit(sql[i]) || sql[i] == '_' || sql[i] == '@' || sql[i] == '#')) i++;
                tokens.Add(new SqlToken { Kind = SqlTokenKind.Variable, Text = sql.Substring(start, i - start).ToUpperInvariant() });
                continue;
            }

            // word
            if (char.IsLetter(c) || c == '_')
            {
                int start = i;
                while (i < n && (char.IsLetterOrDigit(sql[i]) || sql[i] == '_' || sql[i] == '$')) i++;
                tokens.Add(new SqlToken { Kind = SqlTokenKind.Word, Text = sql.Substring(start, i - start).ToUpperInvariant() });
                continue;
            }

            // number
            if (char.IsDigit(c) || (c == '.' && i + 1 < n && char.IsDigit(sql[i + 1])))
            {
                int start = i;
                while (i < n && (char.IsDigit(sql[i]) || sql[i] == '.' || sql[i] == 'e' || sql[i] == 'E')) i++;
                tokens.Add(new SqlToken { Kind = SqlTokenKind.Number, Text = sql.Substring(start, i - start) });
                continue;
            }

            tokens.Add(new SqlToken { Kind = SqlTokenKind.Punctuation, Text = c.ToString() });
            i++;
        }
        return tokens;
    }

    /// <summary>Whitespace, comment and keyword-case insensitive canonical form.</summary>
    public static string Normalize(string? sql)
    {
        var tokens = Tokenize(sql);
        var sb = new StringBuilder();
        foreach (var t in tokens)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(t.Text);
        }
        return sb.ToString();
    }

    /// <summary>Normalized module body with a leading CREATE / ALTER (or CREATE OR ALTER) removed.</summary>
    public static string NormalizeModule(string? definition)
    {
        var tokens = Tokenize(definition);
        int start = 0;
        if (tokens.Count > 0 && (tokens[0].Text == "CREATE" || tokens[0].Text == "ALTER")) start = 1;
        if (start == 1 && tokens.Count > 2 && tokens[1].Text == "OR" && tokens[2].Text == "ALTER") start = 3;
        var sb = new StringBuilder();
        for (int i = start; i < tokens.Count; i++)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(tokens[i].Text);
        }
        return sb.ToString();
    }

    /// <summary>Replaces the leading CREATE (or CREATE OR ALTER) with ALTER so an existing module can be updated.</summary>
    public static string ToAlterScript(string? definition)
    {
        if (string.IsNullOrEmpty(definition)) return definition ?? "";
        var tokens = Tokenize(definition);
        if (tokens.Count == 0) return definition;
        var first = tokens[0].Text;
        if (first != "CREATE" && first != "ALTER") return definition;

        int createStart = FindWord(definition, first, 0);
        if (createStart < 0) return definition;

        if (first == "CREATE" && tokens.Count > 2 && tokens[1].Text == "OR" && tokens[2].Text == "ALTER")
        {
            int orStart = FindWord(definition, "OR", createStart + 6);
            if (orStart < 0) return definition;
            int alterStart = FindWord(definition, "ALTER", orStart + 2);
            if (alterStart < 0) return definition;
            return definition.Substring(0, createStart) + "ALTER" + definition.Substring(alterStart + 5);
        }

        if (first == "ALTER") return definition;
        return definition.Substring(0, createStart) + "ALTER" + definition.Substring(createStart + 6);
    }

    private static int FindWord(string text, string word, int from)
    {
        int i = from;
        int n = text.Length;
        while (i < n)
        {
            char c = text[i];
            if (c == '-' && i + 1 < n && text[i + 1] == '-')
            {
                while (i < n && text[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < n && text[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(text[i] == '*' && text[i + 1] == '/')) i++;
                i = Math.Min(n, i + 2);
                continue;
            }
            if (c == '\'' || c == '[' || c == '"')
            {
                char close = c == '[' ? ']' : c;
                i++;
                while (i < n && text[i] != close) i++;
                i++;
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                int start = i;
                while (i < n && (char.IsLetterOrDigit(text[i]) || text[i] == '_' || text[i] == '@' || text[i] == '#')) i++;
                var token = text.Substring(start, i - start);
                if (string.Equals(token, word, StringComparison.OrdinalIgnoreCase)) return start;
                continue;
            }
            i++;
        }
        return -1;
    }
}

public enum DiffLineKind
{
    Context,
    Added,
    Removed
}

public sealed class DiffLine
{
    public DiffLineKind Kind { get; set; }
    public string Text { get; set; } = "";
}

public static class LineDiffer
{
    /// <summary>Simple LCS line diff, capped so very large modules stay fast.</summary>
    public static List<DiffLine> Diff(string? oldText, string? newText, int cap = 900)
    {
        var a = SplitLines(oldText);
        var b = SplitLines(newText);
        var result = new List<DiffLine>();
        if (a.Count > cap || b.Count > cap)
        {
            foreach (var line in a) result.Add(new DiffLine { Kind = DiffLineKind.Removed, Text = line });
            foreach (var line in b) result.Add(new DiffLine { Kind = DiffLineKind.Added, Text = line });
            return result;
        }
        int n = a.Count, m = b.Count;
        var lcs = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
        {
            for (int j = m - 1; j >= 0; j--)
            {
                lcs[i, j] = string.Equals(a[i].Trim(), b[j].Trim(), StringComparison.OrdinalIgnoreCase)
                    ? lcs[i + 1, j + 1] + 1
                    : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }
        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (string.Equals(a[x].Trim(), b[y].Trim(), StringComparison.OrdinalIgnoreCase))
            {
                result.Add(new DiffLine { Kind = DiffLineKind.Context, Text = b[y] });
                x++; y++;
            }
            else if (lcs[x + 1, y] >= lcs[x, y + 1])
            {
                result.Add(new DiffLine { Kind = DiffLineKind.Removed, Text = a[x] });
                x++;
            }
            else
            {
                result.Add(new DiffLine { Kind = DiffLineKind.Added, Text = b[y] });
                y++;
            }
        }
        while (x < n) { result.Add(new DiffLine { Kind = DiffLineKind.Removed, Text = a[x] }); x++; }
        while (y < m) { result.Add(new DiffLine { Kind = DiffLineKind.Added, Text = b[y] }); y++; }
        return result;
    }

    private static List<string> SplitLines(string? text)
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(text)) return list;
        foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            list.Add(line);
        while (list.Count > 0 && list[list.Count - 1].Trim().Length == 0) list.RemoveAt(list.Count - 1);
        return list;
    }
}
