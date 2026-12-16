# Power BI Partition Load Automation

Loads large SQL Server views into one Power BI model, partition by partition.

## Files

| File | Purpose |
|---|---|
| `views_list.txt` | **Write all view names here**, one per line |
| `views_registry.json` | Partition column and strategy for each view |
| `common.py` | Database connection and logging |
| `analyze_all.py` | Reads columns, row counts and date columns |
| `make_config_all.py` | Creates `configs/<view>.json` with partitions |
| `Program.cs` | Creates tables and partitions in Power BI and loads them |

## Views

    vw_SubjectEncounter
    vw_SubjectBillDetails
    vw_PowerBI_TATStatus
    vw_OrderList
    DIMOrderList
    DIMBillPayment
    DIMOrders
    vw_ItemTransactions

## Requirements
Python with pyodbc, ODBC Driver 17, .NET 10 SDK, Power BI Desktop, database access (VPN).

## How to run

1. Add view names to `views_list.txt`.
2. Open a blank Power BI Desktop file.
3. In PowerShell, set the connection values:

       $env:DB_SERVER = "<server,port>"
       $env:DB_NAME = "<database>"
       $env:DB_USER = "<user>"
       $s = Read-Host "Password" -AsSecureString
       $env:DB_PASSWORD = [System.Net.NetworkCredential]::new('', $s).Password

4. Analyze the views: `python analyze_all.py`
5. Check the partition column of each view in `views_registry.json`.
6. Create the configs: `python make_config_all.py`
7. Find the Power BI port:

       Get-Process msmdsrv | ForEach-Object { Get-NetTCPConnection -OwningProcess $_.Id -State Listen } | Select-Object LocalPort

8. Load one view, or all views if no name is given:

       dotnet run -- <port> <viewName>

9. Save the Power BI file (Ctrl+S).

## Notes
- Running the load again skips loaded partitions and retries failed ones.
- Logs are saved in `logs/`.

## Known issues
- `vw_PowerBI_TATStatus`: int overflow in `IsSTAT`; the October 2025 partition fails.
- `vw_OrderList`: slow load, cause not confirmed.
- Power BI row counts are not yet verified against SQL.