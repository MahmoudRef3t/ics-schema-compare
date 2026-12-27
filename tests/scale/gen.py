#!/usr/bin/env python3
"""Generates the large synthetic schema used by the scale test.

Three databases are produced:
  SRC   - canonical text for every object
  TGT   - same objects, modules reformatted (noise), then variant.sql applied
  IDENT - same objects, reformatted differently, a subset stored as ALTER text

Outputs into --out:
  01_src.sql  02_ident.sql  03_tgt.sql  04_variant.sql  manifest.json
"""
import argparse, json, os, re, sys

SCHEMAS = [str(i) for i in range(1, 28)]      # "1" .. "27"
N_TABLES, N_PROCS, N_VIEWS, N_FUNCS, N_TRIGGERS, N_SYN = 575, 3240, 83, 14, 85, 10

def q(n):  return "[" + str(n).replace("]", "]]") + "]"
def tr(s, n): return q(s) + "." + q(n)

KEYWORDS = ("create alter procedure view function trigger synonym returns return begin end "
            "select from where set nocount on off insert into values after as and or not null "
            "int varchar nvarchar datetime decimal bit max").split()

def noise(sql):
    """Reformat without changing meaning: keyword case, spacing, comments, blank lines."""
    out = []
    for line in sql.split("\n"):
        stripped = line.strip()
        # never touch lines that carry string literals
        if "'" in stripped:
            out.append("   " + stripped)
            continue
        def low(m):
            return m.group(0).lower() if m.group(0).lower() in KEYWORDS else m.group(0)
        out.append("  " + re.sub(r"[A-Za-z_]+", low, stripped) + "   ")
        if re.search(r"\b(AS|BEGIN)\b$", stripped, re.I):
            out.append("")
    return "-- reformatted copy\n" + "\n".join(out) + "\n"

def alter_form(sql):
    return re.sub(r"^\s*CREATE\s+", "ALTER ", sql, count=1, flags=re.I)

def table_name(i):  return "T%03d" % i
def table_schema(i): return SCHEMAS[i % len(SCHEMAS)]

def create_table(i, ident_seed=1):
    s, n = table_schema(i), table_name(i)
    cols = [
        "[C1] int IDENTITY(%d,1) NOT NULL" % ident_seed,
        "[C2] nvarchar(50) NULL",
        "[C3] decimal(18,4) NOT NULL CONSTRAINT %s DEFAULT ((0))" % q("DF_%s_C3" % n),
        "[C4] datetime NULL",
        "[C5] bit NOT NULL CONSTRAINT %s DEFAULT ((0))" % q("DF_%s_C5" % n),
        "[C6] varchar(20) NULL",
        "[C7] int NULL",
        "[C8] nvarchar(max) NULL",
    ]
    body = ",\n    ".join(cols)
    return ("CREATE TABLE %s (\n    %s,\n    CONSTRAINT %s PRIMARY KEY CLUSTERED ([C1])\n)"
            % (tr(s, n), body, q("PK_%s" % n)))

def create_index(i):
    s, n = table_schema(i), table_name(i)
    return "CREATE NONCLUSTERED INDEX %s ON %s ([C2])" % (q("IX_%s_C2" % n), tr(s, n))

def create_check(i):
    s, n = table_schema(i), table_name(i)
    return "ALTER TABLE %s ADD CONSTRAINT %s CHECK ([C5]=(1))" % (tr(s, n), q("CK_%s_C5" % n))

def create_fk(i, ref=0):
    s, n = table_schema(i), table_name(i)
    return ("ALTER TABLE %s ADD CONSTRAINT %s FOREIGN KEY ([C7]) REFERENCES %s ([C1])"
            % (tr(s, n), q("FK_%s_T%03d" % (n, ref)), tr(table_schema(ref), table_name(ref))))

def proc_body(k, tag=None):
    s = SCHEMAS[k % len(SCHEMAS)]
    t = table_name(k % N_TABLES)
    ts = table_schema(k % N_TABLES)
    lit = tag if tag else "P%04d" % k
    return ("CREATE PROCEDURE %s\nAS\nBEGIN\n    SET NOCOUNT ON\n"
            "    SELECT [C1], [C2], '%s' AS [TAG]\n      FROM %s\n     WHERE [C1] > 0\nEND"
            % (tr(s, "SP_%04d" % k), lit, tr(ts, t)))

def view_body(k):
    s = SCHEMAS[k % len(SCHEMAS)]
    t = table_name(k % N_TABLES)
    ts = table_schema(k % N_TABLES)
    return ("CREATE VIEW %s\nAS\nSELECT [C1], [C2], [C3]\n  FROM %s"
            % (tr(s, "VW_%03d" % k), tr(ts, t)))

def func_body(k):
    s = SCHEMAS[k % len(SCHEMAS)]
    return ("CREATE FUNCTION %s (@A int)\nRETURNS int\nAS\nBEGIN\n    RETURN @A + %d\nEND"
            % (tr(s, "FN_%02d" % k), k + 1))

def trigger_body(k, tbl):
    s, n = table_schema(tbl), table_name(tbl)
    return ("CREATE TRIGGER %s ON %s AFTER INSERT\nAS\nBEGIN\n    SET NOCOUNT ON\n    IF UPDATE([C1]) RETURN\nEND"
            % (tr(s, "TR_%03d" % k), tr(s, n)))

def synonym_body(k):
    s = SCHEMAS[k % len(SCHEMAS)]
    return "CREATE SYNONYM %s FOR %s" % (tr(s, "SY_%d" % k), tr(table_schema(k), table_name(k)))

LONG_BODY = ("CREATE PROCEDURE [dbo].[SP_LONG]\nAS\nBEGIN\n    SET NOCOUNT ON\n"
             + "\n".join("    SELECT %d AS [STEP_%d]" % (i, i) for i in range(1, 601))
             + "\nEND")

SPECIALS = [
    ("dbo", "SP With Space",  lambda: "CREATE PROCEDURE [dbo].[SP With Space]\nAS\nBEGIN\n    SET NOCOUNT ON\n    SELECT 1 AS [A]\nEND"),
    ("dbo", "SP.Dotted.Name", lambda: "CREATE PROCEDURE [dbo].[SP.Dotted.Name]\nAS\nBEGIN\n    SET NOCOUNT ON\n    SELECT 2 AS [A]\nEND"),
    ("dbo", "SP_عربي",        lambda: "CREATE PROCEDURE [dbo].[SP_عربي]\nAS\nBEGIN\n    SET NOCOUNT ON\n    SELECT N'مرحبا' AS [A]\nEND"),
    ("dbo", "SP_Brack]et",    lambda: "CREATE PROCEDURE [dbo].[SP_Brack]]et]\nAS\nBEGIN\n    SET NOCOUNT ON\n    SELECT 3 AS [A]\nEND"),
    ("dbo", "SP_LONG",        lambda: LONG_BODY),
]

def build(mode, db):
    """mode: src | ident | tgt"""
    st = []
    def add(sql): st.append(sql)

    add("IF DB_ID(N'%s') IS NOT NULL DROP DATABASE %s" % (db, q(db)))
    add("CREATE DATABASE %s" % q(db))
    add("ALTER DATABASE %s SET COMPATIBILITY_LEVEL = 100" % q(db))
    add("USE %s" % q(db))
    add("SET QUOTED_IDENTIFIER ON")
    add("SET ANSI_NULLS ON")

    for s in SCHEMAS:
        add("CREATE SCHEMA %s" % q(s))

    for i in range(N_TABLES):
        add(create_table(i))
    for i in range(N_TABLES):
        add(create_index(i))
    for i in range(N_TABLES):
        add(create_check(i))
    for i in range(200, 204):
        add(create_fk(i))

    def mod(sql):
        if mode == "src":
            return sql
        return noise(sql)

    for k in range(N_FUNCS):
        add(mod(func_body(k)))
    for k in range(N_VIEWS):
        add(mod(view_body(k)))
    for k in range(N_PROCS):
        body = mod(proc_body(k))
        add(body)
        if mode == "ident" and k % 7 == 0:
            add(noise(alter_form(proc_body(k))))
    for k in range(N_TRIGGERS):
        add(mod(trigger_body(k, 480 + k)))
    for k in range(N_SYN):
        add(mod(synonym_body(k)))

    for s, n, f in SPECIALS:
        add(mod(f()))
        if mode == "ident" and n == "SP_LONG":
            add(noise(alter_form(f())))

    add("CREATE PROCEDURE [dbo].[SP_ENCRYPTED] WITH ENCRYPTION\nAS\nBEGIN\n    SET NOCOUNT ON\n    SELECT 9 AS [A]\nEND")

    # identical body, but created under QUOTED_IDENTIFIER OFF on the target side only
    if mode == "tgt":
        add("SET QUOTED_IDENTIFIER OFF")
    add("CREATE PROCEDURE [dbo].[SP_QI_ONLY]\nAS\nBEGIN\n    SET NOCOUNT ON\n    SELECT 10 AS [A]\nEND")
    if mode == "tgt":
        add("SET QUOTED_IDENTIFIER ON")

    return "\nGO\n".join(st) + "\nGO\n"

def variant():
    st = []
    def add(sql): st.append(sql)
    add("USE [%s]" % "ICSTEST_TGT")
    add("CREATE SCHEMA [102]")

    # --- tables: columns
    for i in (0, 1, 2, 3):
        add("ALTER TABLE %s ADD [C9] int NULL" % tr(table_schema(i), table_name(i)))
    for i in (4, 5, 6):
        add("ALTER TABLE %s ALTER COLUMN [C6] varchar(80) NULL" % tr(table_schema(i), table_name(i)))
    for i in (7, 8):
        add("ALTER TABLE %s DROP COLUMN [C4]" % tr(table_schema(i), table_name(i)))
    for i in (9, 10):
        add("ALTER TABLE %s ALTER COLUMN [C7] int NOT NULL" % tr(table_schema(i), table_name(i)))
    add("ALTER TABLE %s DROP CONSTRAINT %s" % (tr(table_schema(11), table_name(11)), q("DF_%s_C3" % table_name(11))))
    add("ALTER TABLE %s ADD CONSTRAINT %s DEFAULT ((1)) FOR [C3]"
        % (tr(table_schema(11), table_name(11)), q("DF_%s_C3" % table_name(11))))
    # a plain added column on the last of the column-change tables
    add("ALTER TABLE %s ADD [C10] int NULL" % tr(table_schema(12), table_name(12)))
    # only in source
    add("DROP TABLE %s" % tr(table_schema(574), table_name(574)))
    # only in target
    add(create_table(900)); add(create_index(900)); add(create_check(900))

    # --- indexes
    for i in range(100, 105):
        add("CREATE NONCLUSTERED INDEX %s ON %s ([C6])" % (q("IX_%s_C6" % table_name(i)), tr(table_schema(i), table_name(i))))
    for i in range(105, 108):
        add("DROP INDEX %s ON %s" % (q("IX_%s_C2" % table_name(i)), tr(table_schema(i), table_name(i))))

    # --- foreign keys
    add(create_fk(200, ref=1)); add(create_fk(201, ref=1))
    add("ALTER TABLE %s DROP CONSTRAINT %s" % (tr(table_schema(202), table_name(202)), q("FK_%s_T000" % table_name(202))))
    add("ALTER TABLE %s DROP CONSTRAINT %s" % (tr(table_schema(203), table_name(203)), q("FK_%s_T000" % table_name(203))))

    # --- check constraints
    for i in (300, 301):
        add("ALTER TABLE %s ADD CONSTRAINT %s CHECK ([C7] IS NULL OR [C7] > 0)"
            % (tr(table_schema(i), table_name(i)), q("CK_%s_C7" % table_name(i))))
    add("ALTER TABLE %s DROP CONSTRAINT %s" % (tr(table_schema(302), table_name(302)), q("CK_%s_C5" % table_name(302))))

    # --- procedures: 20 bodies changed
    for k in range(10, 30):
        add(alter_form(proc_body(k, tag="CHANGED_%04d" % k)))
    # special names
    for s, n, f in SPECIALS:
        add(alter_form(f()).replace("SELECT 1 AS [A]", "SELECT 11 AS [A]").replace("SELECT 2 AS [A]", "SELECT 12 AS [A]")
            .replace("SELECT 3 AS [A]", "SELECT 13 AS [A]").replace("مرحبا", "أهلا")
            .replace("SELECT 600 AS [STEP_600]", "SELECT 6000 AS [STEP_600]"))
    # only in source
    for k in (5, 6, 7):
        add("DROP PROCEDURE %s" % tr(SCHEMAS[k % len(SCHEMAS)], "SP_%04d" % k))
    # only in target
    for k in (9001, 9002):
        add(proc_body(k))

    # --- views
    for k in range(4):
        add(alter_form(view_body(k)).replace("[C3]", "[C3], [C4]"))
    add("DROP VIEW %s" % tr(SCHEMAS[4 % len(SCHEMAS)], "VW_004"))
    add(view_body(900))

    # --- functions
    for k in (0, 1):
        add(alter_form(func_body(k)).replace("RETURN @A + %d" % (k + 1), "RETURN @A + %d" % (k + 100)))
    # --- triggers
    for k in range(3):
        add(alter_form(trigger_body(k, 480 + k)).replace("IF UPDATE([C1]) RETURN", "IF UPDATE([C1]) RETURN\n    PRINT 'x'"))
    add(trigger_body(900, 490))
    # --- synonyms
    add("DROP SYNONYM %s" % tr(SCHEMAS[0], "SY_0"))
    add("CREATE SYNONYM %s FOR %s" % (tr(SCHEMAS[0], "SY_0"), tr(SCHEMAS[1], table_name(1))))
    add("DROP SYNONYM %s" % tr(SCHEMAS[1], "SY_1"))
    add("CREATE SYNONYM %s FOR %s" % (tr(SCHEMAS[2], "SY_900"), tr(SCHEMAS[2], table_name(2))))
    return "\nGO\n".join(st) + "\nGO\n"

def manifest():
    exp = []
    def add(kind, schema, name, status="Different"):
        exp.append({"kind": kind, "name": name if kind == "Schema" else schema + "." + name, "status": status})
    add("Schema", "102", "102", "OnlyInTarget")
    for i in (0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12):
        add("Table", table_schema(i), table_name(i))
    add("Table", table_schema(574), table_name(574), "OnlyInSource")
    add("Table", table_schema(900), table_name(900), "OnlyInTarget")
    for i in range(100, 108):
        add("Table", table_schema(i), table_name(i))
    for i in (200, 201, 202, 203):
        add("Table", table_schema(i), table_name(i))
    for i in (300, 301, 302):
        add("Table", table_schema(i), table_name(i))
    for k in range(10, 30):
        add("StoredProcedure", SCHEMAS[k % len(SCHEMAS)], "SP_%04d" % k)
    add("StoredProcedure", "dbo", "SP With Space")
    add("StoredProcedure", "dbo", "SP.Dotted.Name")
    add("StoredProcedure", "dbo", "SP_عربي")
    add("StoredProcedure", "dbo", "SP_Brack]et")
    add("StoredProcedure", "dbo", "SP_LONG")
    add("StoredProcedure", "dbo", "SP_QI_ONLY")
    for k in (5, 6, 7):
        add("StoredProcedure", SCHEMAS[k % len(SCHEMAS)], "SP_%04d" % k, "OnlyInSource")
    for k in (9001, 9002):
        add("StoredProcedure", SCHEMAS[k % len(SCHEMAS)], "SP_%04d" % k, "OnlyInTarget")
    for k in range(4):
        add("View", SCHEMAS[k % len(SCHEMAS)], "VW_%03d" % k)
    add("View", SCHEMAS[4 % len(SCHEMAS)], "VW_004", "OnlyInSource")
    add("View", SCHEMAS[900 % len(SCHEMAS)], "VW_900", "OnlyInTarget")
    for k in (0, 1):
        add("Function", SCHEMAS[k % len(SCHEMAS)], "FN_%02d" % k)
    for k in range(3):
        add("Trigger", table_schema(480 + k), "TR_%03d" % k)
    add("Trigger", table_schema(490), "TR_900", "OnlyInTarget")
    add("Synonym", SCHEMAS[0], "SY_0")
    add("Synonym", SCHEMAS[1], "SY_1", "OnlyInSource")
    add("Synonym", SCHEMAS[2], "SY_900", "OnlyInTarget")

    counts = {}
    for e in exp:
        counts[e["kind"]] = counts.get(e["kind"], 0) + 1
    return {
        "expected": exp,
        "counts": counts,
        "total": len(exp),
        "neverDifferent": ["dbo.SP_ENCRYPTED"],
        "sourceObjects": {"tables": N_TABLES, "procedures": N_PROCS, "views": N_VIEWS,
                          "functions": N_FUNCS, "triggers": N_TRIGGERS, "synonyms": N_SYN,
                          "schemas": len(SCHEMAS)},
        "compatLevel": 100,
    }

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    files = {
        "01_src.sql": build("src", "ICSTEST_SRC"),
        "02_ident.sql": build("ident", "ICSTEST_IDENT"),
        "03_tgt.sql": build("tgt", "ICSTEST_TGT"),
        "04_variant.sql": variant(),
    }
    for name, text in files.items():
        with open(os.path.join(a.out, name), "w", encoding="utf-8") as f:
            f.write(text)
        print("%-16s %8.1f KB" % (name, len(text) / 1024.0))
    with open(os.path.join(a.out, "manifest.json"), "w", encoding="utf-8") as f:
        json.dump(manifest(), f, ensure_ascii=False, indent=2)
    print("expected changed objects:", manifest()["total"], manifest()["counts"])

if __name__ == "__main__":
    main()
