using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using ReportApi.Models;
using ReportApi.Reports;

namespace ReportApi.Reports.VaR;

/// <summary>
/// VaR report — reads etl.TRCP1_DataDictionary, pivots DataKey rows into
/// generic ReportRows with columns: Hierarchy | Net | VaRLimit.
/// </summary>
public class VaRReportBuilder : IReportBuilder
{
    // ── Column keys — used in both BuildSchema() and FetchRowsAsync() ──
    public const string ColHierarchy = "hierarchy";
    public const string ColNet       = "net";
    public const string ColVaRLimit  = "varLimit";

    // ── DataKey prefixes in etl.TRCP1_DataDictionary ──────────────────
    private const string NetPrefix = "DPG_VAR_Net_";
    private const string VarPrefix = "DPG_VAR_VaR*_";

    // ── DataKey suffix token → (displayName, depth, isSummary) ────────
    private static readonly Dictionary<string, (string Name, int Depth, bool IsSummary)> TokenMap
        = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Net"]                              = ("VaR",                            0, true),
        ["HK Trading_HK"]                    = ("HK Trading (HK)",               2, false),
        ["LN Trading_LN"]                    = ("LN Trading (LN)",               2, false),
        ["NY Linear Trading_LATAM"]          = ("Linear Trading (LATAM)",        2, false),
        ["NY Linear Trading_NYRates"]        = ("Linear Trading (NY Rates)",     2, false),
        ["NY Non-Linear Trading_NYOption"]   = ("Non-Linear Trading (NY Option)",2, false),
    };

    private static readonly List<string> DisplayOrder =
    [
        "Net",
        "HK Trading_HK",
        "LN Trading_LN",
        "NY Linear Trading_LATAM",
        "NY Linear Trading_NYRates",
        "NY Non-Linear Trading_NYOption",
    ];

    private readonly string _connectionString;
    private readonly ILogger<VaRReportBuilder> _logger;

    public VaRReportBuilder(IConfiguration config, ILogger<VaRReportBuilder> logger)
    {
        _connectionString = config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not configured.");
        _logger = logger;
    }

    // ── IReportBuilder ────────────────────────────────────────────────

    public string ReportId    => "var";
    public string ReportTitle => "VaR Hierarchy Report";

    public IReadOnlyList<string> AllowedRevalTypes =>
        ["EOD", "INTRADAY", "10DAY", "WEEKLY"];

    /// <summary>
    /// Returns the column schema for this report.
    /// The UI reads this to know what columns to render, in what order,
    /// with what headers and formatting — without any hard-coding.
    /// </summary>
    public IReadOnlyList<ColumnDescriptor> BuildSchema() =>
    [
        new()
        {
            Key       = ColHierarchy,
            Header    = "Hierarchy",
            DataType  = "string",
            Order     = 1,
            NullText  = "–",
            Sortable  = false,
            StyleHint = "indent-depth",   // UI uses row.Columns["depth"] for indentation
        },
        new()
        {
            Key      = ColNet,
            Header   = "Net",
            DataType = "number",
            Format   = "decimal:10",
            NullText = "None",
            Order    = 2,
        },
        new()
        {
            Key      = ColVaRLimit,
            Header   = "VaR Limit",
            DataType = "number",
            Format   = "decimal:2",
            NullText = "None",
            Order    = 3,
        },
    ];

    /// <summary>
    /// Fetches and pivots DataKey rows into generic ReportRows.
    /// </summary>
    public async Task<IReadOnlyList<ReportRow>> FetchRowsAsync(
        ReportRequest request, CancellationToken ct = default)
    {
        const string sql = """
            SELECT SystemDate, Site, RevalType, DataKey, Value, ValueTxt, RunTime
            FROM   etl.TRCP1_DataDictionary
            WHERE  SystemDate = @SystemDate
              AND  RevalType  = @RevalType
              AND  (DataKey LIKE 'DPG_VAR_Net_%' OR DataKey LIKE 'DPG_VAR_VaR*_%')
            ORDER BY DataKey;
            """;

        _logger.LogInformation(
            "VaR: querying TRCP1_DataDictionary for Date={D}, RevalType={T}",
            request.ReportDate.ToString("yyyy-MM-dd"), request.RevalType);

        await using var conn = new SqlConnection(_connectionString);

        var dp = new DynamicParameters();
        dp.Add("@SystemDate", request.ReportDate.Date, DbType.Date);
        dp.Add("@RevalType",  request.RevalType,       DbType.String, size: 50);

        var raw = (await conn.QueryAsync<DataDictionaryRow>(
            new CommandDefinition(sql, dp, cancellationToken: ct))).ToList();

        _logger.LogInformation("VaR: {N} raw rows returned.", raw.Count);

        return PivotToReportRows(raw);
    }

    /// <summary>
    /// Computes a footer summary: total net, count of limit breaches, etc.
    /// </summary>
    public Dictionary<string, object?> BuildSummary(IReadOnlyList<ReportRow> rows)
    {
        var leafRows = rows.Where(r =>
            r.Columns.TryGetValue(ColHierarchy, out var h) && h?.ToString() != "VaR").ToList();

        var totalNet = leafRows
            .Select(r => r.Columns.TryGetValue(ColNet, out var v) && v is decimal d ? d : 0m)
            .Sum();

        var breaches = rows.Count(r =>
            r.Annotations.Flags.TryGetValue("IsLimitBreached", out var f) && f is true);

        var negativeRows = rows.Count(r =>
            r.Annotations.Flags.TryGetValue("HasNegativeNet", out var f) && f is true);

        return new Dictionary<string, object?>
        {
            ["totalNet"]           = totalNet,
            ["limitBreachCount"]   = breaches,
            ["negativeNetCount"]   = negativeRows,
            ["highSeverityCount"]  = rows.Count(r => r.Annotations.Severity == "HIGH"),
            ["mediumSeverityCount"]= rows.Count(r => r.Annotations.Severity == "MEDIUM"),
        };
    }

    // ── Pivoting ──────────────────────────────────────────────────────

    private IReadOnlyList<ReportRow> PivotToReportRows(List<DataDictionaryRow> raw)
    {
        var netByToken = new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase);
        var varByToken = new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in raw)
        {
            var (prefix, token) = SplitDataKey(r.DataKey);
            if (token is null) continue;

            if (prefix == NetPrefix) netByToken[token] = r.Value;
            else if (prefix == VarPrefix) varByToken[token] = r.Value;
        }

        var allTokens = netByToken.Keys.Union(varByToken.Keys, StringComparer.OrdinalIgnoreCase)
                                       .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var rowMap = new Dictionary<string, ReportRow>(StringComparer.OrdinalIgnoreCase);

        foreach (var token in allTokens)
        {
            if (!TokenMap.TryGetValue(token, out var meta))
            {
                _logger.LogWarning("VaR: unknown token '{T}' — auto-naming.", token);
                meta = (Name: AutoName(token), Depth: 1, IsSummary: false);
            }

            var reportRow = new ReportRow();
            reportRow.Columns[ColHierarchy] = meta.Name;
            reportRow.Columns[ColNet]       = netByToken.GetValueOrDefault(token);
            reportRow.Columns[ColVaRLimit]  = varByToken.GetValueOrDefault(token);

            // Structural metadata stored as extra columns for the UI
            // (not in schema headers, but available for indent/tree rendering)
            reportRow.Columns["depth"]     = meta.Depth;
            reportRow.Columns["isSummary"] = meta.IsSummary;

            rowMap[token] = reportRow;
        }

        // Return rows in defined display order
        var ordered = new List<ReportRow>();
        foreach (var token in DisplayOrder)
            if (rowMap.TryGetValue(token, out var r)) ordered.Add(r);

        // Append any tokens not in the predefined order
        foreach (var token in allTokens)
            if (!DisplayOrder.Contains(token, StringComparer.OrdinalIgnoreCase)
                && rowMap.TryGetValue(token, out var r))
                ordered.Add(r);

        return ordered.AsReadOnly();
    }

    private static (string? prefix, string? token) SplitDataKey(string dataKey)
    {
        if (dataKey.StartsWith(NetPrefix, StringComparison.OrdinalIgnoreCase))
            return (NetPrefix, dataKey[NetPrefix.Length..]);
        if (dataKey.StartsWith(VarPrefix, StringComparison.OrdinalIgnoreCase))
            return (VarPrefix, dataKey[VarPrefix.Length..]);
        return (null, null);
    }

    private static string AutoName(string token)
    {
        var i = token.LastIndexOf('_');
        return i > 0 ? $"{token[..i]} ({token[(i + 1)..]})" : token;
    }
}
