import json, os, time, datetime as dt
from common import connect, q, Log, SERVER, DATABASE

def build_partitions(view, months, target):
    """months: sorted [(year, month, rows)]. Adjacent months merge upto target; latest month thaniya."""
    groups = []
    for n, (y, m, rows) in enumerate(months):
        last = n == len(months) - 1
        if groups and not last and groups[-1][2] + rows <= target:
            groups[-1][2] += rows
        else:
            groups.append([y, m, rows])
    out = []
    for n, (y, m, rows) in enumerate(groups):
        start = None if n == 0 else dt.date(y, m, 1).isoformat()
        end = None if n == len(groups) - 1 else dt.date(groups[n + 1][0], groups[n + 1][1], 1).isoformat()
        out.append({"name": f"{view}_{y}{m:02d}", "start": start, "end": end, "expectedRows": rows})
    return out

def main():
    log = Log("config")
    cur = connect().cursor()
    os.makedirs("configs", exist_ok=True)
    entries = json.load(open("views_registry.json", encoding="utf-8"))
    for i, e in enumerate(entries, 1):
        t = time.time()
        schema, view, col = e["schema"], e["view"], e.get("dateColumn")
        path = f"configs/{view}.json"
        if os.path.exists(path):
            os.remove(path)
        try:
            cols = cur.execute(
                "SELECT COLUMN_NAME, DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS "
                "WHERE TABLE_SCHEMA = ? AND TABLE_NAME = ? ORDER BY ORDINAL_POSITION", schema, view).fetchall()
            source = f"{q(schema)}.{q(view)}"
            if e["strategy"] == "date":
                rows = cur.execute(
                    f"SELECT YEAR({q(col)}), MONTH({q(col)}), COUNT_BIG(*) FROM {source} "
                    f"GROUP BY YEAR({q(col)}), MONTH({q(col)})").fetchall()
                
                nulls = sum(r[2] for r in rows if r[0] is None)
                months = sorted(tuple(r) for r in rows if r[0] is not None)
                if not months:
                    raise ValueError("date values illa")
                parts = build_partitions(view, months, e.get("targetRows", 200000))
                parts[0]["expectedRows"] += nulls
                total = sum(r[2] for r in rows)
                
            else:
                total = cur.execute(f"SELECT COUNT_BIG(*) FROM {source}").fetchone()[0]
                col = None
                parts = [{"name": f"{view}_all", "start": None, "end": None, "expectedRows": total}]
            if sum(p["expectedRows"] for p in parts) != total:
                raise ValueError("partition total != view total")
            json.dump({"order": i, "server": SERVER, "database": DATABASE, "schema": schema, "view": view,
                       "dateColumn": col, "totalRows": total,
                       "columns": [{"name": c, "sqlType": s} for c, s in cols], "partitions": parts},
                      open(path, "w", encoding="utf-8"), indent=2)
            log(f"{view} : {len(cols)} columns | {total} rows | {len(parts)} partitions | {time.time()-t:.1f} s")
        except Exception as ex:
            log(f"{view} : FAILED | {ex}")

if __name__ == "__main__":
    main()