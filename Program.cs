using System.Diagnostics;
using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;

if (args.Length < 1)
{
    Console.WriteLine("Usage: dotnet run -- <port> [viewName]");
    return;
}

Directory.CreateDirectory("logs");
using var logFile = new StreamWriter($"logs/load_{DateTime.Now:yyyyMMdd_HHmmss}.log") { AutoFlush = true };
void Log(string s = "") { Console.WriteLine(s); logFile.WriteLine(s); }

var configs = Directory.GetFiles("configs", "*.json")
    .Select(f => System.Text.Json.JsonSerializer.Deserialize<ViewConfig>(File.ReadAllText(f),
        new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!)
    .Where(c => args.Length < 2 || c.View.Equals(args[1], StringComparison.OrdinalIgnoreCase))
    .OrderBy(c => c.Order)
    .ToList();
if (configs.Count == 0) { Log("configs folder-la onnum illa."); return; }

using var server = new Server();
server.Connect($"Data Source=localhost:{args[0]}");
Model model = server.Databases[0].Model;

var grand = Stopwatch.StartNew();
var failures = new List<string>();
var verify = new List<string>();
long grandRows = 0;

for (int v = 0; v < configs.Count; v++)
{
    var cfg = configs[v];
    string tableName = cfg.View.StartsWith("vw_") ? cfg.View[3..] : cfg.View;
    var cols = cfg.Columns.Where(c => Map(c.SqlType) != null).ToList();
    var viewTime = Stopwatch.StartNew();

    Log("==================================================");
    Log($"VIEW {v + 1}/{configs.Count} : {cfg.View}");
    Log($"Columns          : {cols.Count}");
    foreach (var c in cfg.Columns.Where(x => Map(x.SqlType) == null))
        Log($"  (skipped column {c.Name}, type {c.SqlType})");
    Log($"Total records    : {cfg.TotalRows}");
    Log($"Total partitions : {cfg.Partitions.Count}");
    Log("--------------------------------------------------");

    int ok = 0, skipped = 0, failed = 0;
    try
    {
        bool exists = model.Tables.Contains(tableName);
        Table table = exists ? model.Tables[tableName] : new Table { Name = tableName };

        if (exists)
        {
            // config maari irundha duplicate rows varum, so touch panna koodaadhu
            bool same = table.Partitions.Count == cfg.Partitions.Count && cfg.Partitions.All(p =>
                table.Partitions.Contains(p.Name) &&
                table.Partitions[p.Name].Source is MPartitionSource s && s.Expression == BuildM(cfg, cols, p));
            if (!same) throw new Exception("Config maari irukku. Power BI-la indha table-a delete panni thirumba run pannunga.");
        }
        else
        {
            foreach (var c in cols)
            {
                var col = new DataColumn { Name = c.Name, DataType = Map(c.SqlType)!.Value, SourceColumn = c.Name };
                if (c.Name.EndsWith("ID") || c.Name.EndsWith("Id") || c.Name.EndsWith("No"))
                    col.SummarizeBy = AggregateFunction.None;
                table.Columns.Add(col);
            }
            foreach (var p in cfg.Partitions)
                table.Partitions.Add(new Partition { Name = p.Name, Source = new MPartitionSource { Expression = BuildM(cfg, cols, p) } });
            model.Tables.Add(table);
            model.SaveChanges();
        }

        for (int i = 0; i < cfg.Partitions.Count; i++)
        {
            var p = cfg.Partitions[i];
            var part = table.Partitions[p.Name];
            string head = $"Partition {i + 1} : {p.Name} | {p.ExpectedRows} rows";
            if (part.State == ObjectState.Ready || part.State == ObjectState.CalculationNeeded)
            {
                skipped++;
                Log($"{head} | SKIP (already loaded)");
                continue;
            }
            var sw = Stopwatch.StartNew();
            try
            {
                part.RequestRefresh(RefreshType.DataOnly);
                model.SaveChanges();
                ok++;
                Log($"{head} | {sw.Elapsed.TotalSeconds:F1} s");
            }
            catch (Exception ex)
            {
                failed++;
                failures.Add($"{cfg.View} / {p.Name}");
                Log($"{head} | FAILED after {sw.Elapsed.TotalSeconds:F1} s | {ex.Message}");
                model.UndoLocalChanges();
            }
        }
        grandRows += cfg.TotalRows;
        verify.Add($"ROW(\"Table\", \"{tableName}\", \"PowerBI\", COUNTROWS('{tableName}'), \"SqlAtConfig\", {cfg.TotalRows})");
    }
    catch (Exception ex)
    {
        failures.Add(cfg.View);
        Log($"VIEW FAILED : {ex.Message}");
        model.UndoLocalChanges();
    }
    Log("--------------------------------------------------");
    Log($"Total time for view {v + 1} : {viewTime.Elapsed.TotalMinutes:F1} min   (Loaded={ok}, Skipped={skipped}, Failed={failed})");
}

Log("==================================================");
var calc = Stopwatch.StartNew();
try
{
    model.RequestRefresh(RefreshType.Calculate);
    model.SaveChanges();
    Log($"CALCULATE time : {calc.Elapsed.TotalSeconds:F1} s");
}
catch (Exception ex)
{
    failures.Add("CALCULATE");
    Log($"CALCULATE FAILED : {ex.Message}");
    model.UndoLocalChanges();
}

Log($"GRAND TOTAL    : {verify.Count} views | {grandRows} records (expected) | {grand.Elapsed.TotalMinutes:F1} min");
Log($"FAILED list    : {(failures.Count == 0 ? "None" : string.Join(", ", failures))}");

if (verify.Count > 0)
{
    string body = verify.Count == 1 ? verify[0] : "UNION(\n  " + string.Join(",\n  ", verify) + "\n)";
    File.WriteAllText("verify.dax", "EVALUATE\n" + body + "\n");
    Log("Verify: verify.dax file-a Power BI DAX query view-la run pannunga.");
}

static DataType? Map(string t) => t switch
{
    "int" or "bigint" or "smallint" or "tinyint" => DataType.Int64,
    "decimal" or "numeric" or "money" or "smallmoney" => DataType.Decimal,
    "datetime" or "datetime2" or "date" or "smalldatetime" or "time" => DataType.DateTime,
    "float" or "real" => DataType.Double,
    "bit" => DataType.Boolean,
    "char" or "nchar" or "varchar" or "nvarchar" or "text" or "ntext" or "uniqueidentifier" => DataType.String,
    _ => null   // binary, image, timestamp, xml etc: load panna maattom
};

static string MText(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

static string BuildM(ViewConfig cfg, List<Col> cols, Part p)
{
    string Value(string iso)
    {
        var d = DateTime.Parse(iso);
        string type = cfg.Columns.First(c => c.Name == cfg.DateColumn).SqlType;
        return type == "date" ? $"#date({d.Year}, {d.Month}, {d.Day})" : $"#datetime({d.Year}, {d.Month}, {d.Day}, 0, 0, 0)";
    }

    var filters = new List<string>();
    if (p.Start != null) filters.Add($"[#{MText(cfg.DateColumn!)}] >= {Value(p.Start)}");
    if (p.End != null)
    {
        string col = $"[#{MText(cfg.DateColumn!)}]";
        string before = $"{col} < {Value(p.End)}";
        filters.Add(p.Start == null ? $"({col} = null or {before})" : before);
    }
    var steps = new List<string>
    {
        $"Source = Sql.Database({MText(cfg.Server)}, {MText(cfg.Database)}, [CommandTimeout = #duration(0, 1, 0, 0)])",
        $"T = Source{{[Schema={MText(cfg.Schema)}, Item={MText(cfg.View)}]}}[Data]"
    };
    string last = "T";
    if (filters.Count > 0)
    {
        steps.Add($"Filtered = Table.SelectRows(T, each {string.Join(" and ", filters)})");
        last = "Filtered";
    }
    if (cols.Count < cfg.Columns.Count)
    {
        steps.Add($"Selected = Table.SelectColumns({last}, {{{string.Join(", ", cols.Select(c => MText(c.Name)))}}})");
        last = "Selected";
    }
    return "let\n  " + string.Join(",\n  ", steps) + "\nin\n  " + last;
}

record Col(string Name, string SqlType);
record Part(string Name, string? Start, string? End, long ExpectedRows);
record ViewConfig(int Order, string Server, string Database, string Schema, string View, string? DateColumn,
    long TotalRows, List<Col> Columns, List<Part> Partitions);