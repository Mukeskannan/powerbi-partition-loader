import csv, json, os, sys, time
from common import connect, q, Log

SINGLE_BELOW = 200_000
DATE_TYPES = ("date", "datetime", "datetime2", "smalldatetime")
PREFERRED = ("bill", "order", "encounter", "trans", "collect", "regist", "payment")

def score(col):
    n = col.lower()
    s = 10 if any(w in n for w in PREFERRED) else 0
    return s - (5 if "created" in n else 0)

log = Log("analyze")
cur = connect().cursor()
registry = {}
if os.path.exists("views_registry.json") and "--reset" not in sys.argv:
    registry = {e["view"]: e for e in json.load(open("views_registry.json", encoding="utf-8"))}

names = [l.strip() for l in open("views_list.txt", encoding="utf-8-sig") if l.strip()]
result, summary = [], []
for i, full in enumerate(names, 1):
    start = time.time()
    schema, view = full.split(".", 1) if "." in full else (None, full)
    log(f"\nVIEW {i}/{len(names)} : {view}")
    try:
        found = [r[0] for r in cur.execute(
            "SELECT TABLE_SCHEMA FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = ?", view).fetchall()]
        if schema is None:
            if len(found) != 1:
                raise ValueError(f"schema kandupidikka mudiyala {found}; views_list.txt-la schema.name ezhudhunga")
            schema = found[0]
        cols = cur.execute(
            "SELECT COLUMN_NAME, DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS "
            "WHERE TABLE_SCHEMA = ? AND TABLE_NAME = ? ORDER BY ORDINAL_POSITION", schema, view).fetchall()
        if not cols:
            raise ValueError("columns illa (name / permission check pannunga)")
        dates = [c for c, t in cols if t in DATE_TYPES]
        parts = ["COUNT_BIG(*)"]
        for c in dates:
            parts += [f"MIN({q(c)})", f"MAX({q(c)})",
                      f"SUM(CASE WHEN {q(c)} IS NULL THEN 1 ELSE 0 END)",
                      f"SUM(CASE WHEN {q(c)} < '19010101' THEN 1 ELSE 0 END)"]
        row = cur.execute(f"SELECT {', '.join(parts)} FROM {q(schema)}.{q(view)}").fetchone()
        total = row[0]
        log(f"Columns       : {len(cols)}")
        log(f"Total records : {total}")
        good = []
        for k, c in enumerate(dates):
            mn, mx, nulls, dummy = row[1 + k * 4: 5 + k * 4]
            log(f"  date column {c}: min={mn} max={mx} nulls={nulls or 0} dummy1900={dummy or 0}")
            low = c.lower()
            if total and not nulls and not dummy and "modif" not in low and "updat" not in low:
                good.append(c)
        best = max(good, key=score) if good else None
        note = ""
        if total < SINGLE_BELOW:
            strategy, column = "single", None
        elif best:
            strategy, column = "date", best
            note = "options: " + ", ".join(good)
        else:
            strategy, column = "single", None
            note = "REVIEW: big view, safe date column illa"
        entry = registry.get(view) or {"schema": schema, "view": view, "strategy": strategy,
                                       "dateColumn": column, "targetRows": 200000}
        result.append(entry)
        log(f"Suggested     : {strategy} {column or ''} {note}")
        log(f"In registry   : {entry['strategy']} {entry['dateColumn'] or ''}")
        summary.append([view, len(cols), total, strategy, column or "", note, round(time.time() - start, 1)])
    except Exception as ex:
        log(f"FAILED        : {ex}")
        if view in registry:
            result.append(registry[view])
        summary.append([view, "", "", "FAILED", "", str(ex), round(time.time() - start, 1)])
    log(f"Time          : {time.time() - start:.1f} s")

json.dump(result, open("views_registry.json", "w", encoding="utf-8"), indent=2)
with open("analysis_summary.csv", "w", newline="", encoding="utf-8") as f:
    w = csv.writer(f)
    w.writerow(["view", "columns", "rows", "suggested", "dateColumn", "note", "seconds"])
    w.writerows(summary)
log("\nSaved: views_registry.json, analysis_summary.csv")