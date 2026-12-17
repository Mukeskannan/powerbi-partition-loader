# Power BI Partition Load Automation

Loads large SQL Server views into one Power BI Desktop model, partition by partition.

## Files

| File | Purpose |
|---|---|
| `views_list.txt` | All view names, one per line |
| `views_registry.json` | Partition strategy and date column per view |
| `common.py` | Database connection and logging |
| `analyze_all.py` | Reads columns, row counts and date columns |
| `make_config_all.py` | Creates `configs/<view>.json` |
| `Program.cs`, `LoadViews.csproj` | C# loader (Tabular Object Model) |

## Flow: start to stop

1. **List views:** add view names to `views_list.txt`.
2. **Connect:** turn on VPN and set the environment variables.
3. **Analyze:** `analyze_all.py` reads each view and suggests a date column.
4. **Review:** check `views_registry.json`. For a new view, you can add the entry by hand.
5. **Config:** `make_config_all.py` counts rows per month and groups months into partitions of about 200,000 rows.
6. **Open Power BI:** open a blank file (first load) or the saved file, and find the port.
7. **Create:** `Program.cs` creates each table and its partitions if they do not exist.
8. **Load:** each partition is loaded with `DataOnly`. Loaded partitions are skipped. A failed partition does not stop the run.
9. **Calculate:** runs once at the end.
10. **Save:** press Ctrl+S in Power BI.
11. **Verify:** compare Power BI row counts with SQL row counts.

## Requirements
Python with pyodbc, ODBC Driver 17, .NET 10 SDK, Power BI Desktop, database access.

## Run (PowerShell)

    $env:DB_SERVER = "<server,port>"
    $env:DB_NAME = "<database>"
    $env:DB_USER = "<user>"
    $s = Read-Host "Password" -AsSecureString
    $env:DB_PASSWORD = [System.Net.NetworkCredential]::new('', $s).Password

    python analyze_all.py
    python make_config_all.py

    Get-Process msmdsrv | ForEach-Object { Get-NetTCPConnection -OwningProcess $_.Id -State Listen } | Select-Object LocalPort

    dotnet run -- <port>              # all views
    dotnet run -- <port> <viewName>   # one view

## Notes
- `analyze_all.py` drops registry entries for views not in `views_list.txt`.
- A rerun does not add new rows to partitions that are already loaded.
- If a view's partition split changes, delete that table in Power BI and load it again.
- Logs are written to `logs/`.

## Results (16-17 Dec 2026)
9 views loaded. Row counts match for 8 views, within a few rows because the source is live.

## Known issues
- `vw_PowerBI_TATStatus`: October 2025 partition fails (`IsSTAT` int overflow in the view).
- `vw_OrderList`: slow load (about 42 minutes), cause not confirmed.
- New rows need a latest-partition refresh, which is not built yet.