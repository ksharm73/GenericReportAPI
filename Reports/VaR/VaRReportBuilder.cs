using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using ReportApi.Models;
using ReportApi.Reports;

namespace ReportApi.Reports.VaR;

/// <summary>
/// VaR Hierarchy Report.
///
/// Source: etl.TRCP1_DataDictionary
///   DataKey pattern "DPG_VAR_Net_*"  → numeric value goes in the "net" column
///   DataKey pattern "DPG_VAR_VaR*_*" → numeric value goes in the "varLimit" column
///
/// Schema declares:
///   Columns        → label column (hierarchy) + value columns (net, varLimit)
///   DataKeyMappings → exact DataKey → label text → which value column it populates
///
/// The pivoting logic in FetchRowsAsync uses only the schema mappings —
/// no hard-coded column names exist outside of this file.
/// </summary>
public class VaRReportBuilder : IReportBuilder
{
    // ── Column key constants (used only within this file) ─────────────
    private const string ColLabel    = "hierarchy";
    private const string ColNet      = "net";
    private const string ColVarLimit = "varLimit";

    private readonly string _connectionString;
    private readonly ILogger<VaRReportBuilder> _logger;

    public VaRReportBuilder(IConfiguration config, ILogger<VaRReportBuilder> logger)
    {
        _connectionString = config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException(
                "Connection string 'DefaultConnection' is not configured.");
        _logger = logger;
    }

    // ── Identity ──────────────────────────────────────────────────────

    public string ReportId    => "var";
    public string ReportTitle => "VaR Hierarchy Report";

    public IReadOnlyList<string> AllowedRevalTypes =>
        ["EOD", "INTRADAY", "10DAY", "WEEKLY"];

    // ── Schema ────────────────────────────────────────────────────────

    /// <summary>
    /// Defines the full schema the UI needs to render the table.
    ///
    /// Columns section:
    ///   hierarchy  (role=label)  → first column, shows LabelText
    ///   net        (role=value)  → "Net" column
    ///   varLimit   (role=value)  → "VaR Limit" column
    ///
    /// DataKeyMappings section:
    ///   Each entry says: "DataKey X → show label Y in the hierarchy column
    ///                                  → put its Value in column Z"
    ///   Example:
    ///     DataKey="DPG_VAR_Net_HK Trading_HK", LabelText="HK Trading (HK)", ValueColumn="net"
    ///     → row label is "HK Trading (HK)", Value 362766.60 appears under Net
    ///
    ///     DataKey="DPG_VAR_VaR*_Net", LabelText="VaR", ValueColumn="varLimit"
    ///     → same label row "VaR", its Value appears under VaR Limit
    /// </summary>
    public ReportSchema BuildSchema() => new()
    {
        Columns =
        [
            new ColumnDescriptor
            {
                Key        = ColLabel,
                Header     = "Hierarchy",
                ColumnRole = "label",
                DataType   = "string",
                Order      = 1,
                NullText   = "–",
                Sortable   = false,
                StyleHint  = "indent-by-depth",  // UI reads RowMeta.Depth for indentation px
                IsRequired = true,
            },
            new ColumnDescriptor
            {
                Key        = ColNet,
                Header     = "Net",
                ColumnRole = "value",
                DataType   = "number",
                Format     = "decimal:10",
                NullText   = "None",
                Order      = 2,
                Sortable   = true,
                IsRequired = true,
            },
            new ColumnDescriptor
            {
                Key        = ColVarLimit,
                Header     = "VaR Limit",
                ColumnRole = "value",
                DataType   = "number",
                Format     = "decimal:2",
                NullText   = "None",
                Order      = 3,
                Sortable   = true,
                IsRequired = true,
            },
        ],

        // ── DataKey → Label → ValueColumn mappings ────────────────────
        // RowOrder controls top-to-bottom position in the rendered table.
        // Each DataKey's numeric Value is placed in the column named by ValueColumn.
        // Rows sharing the same LabelText are merged into one table row
        // (e.g. "VaR" row gets Net from DPG_VAR_Net_Net AND VaRLimit from DPG_VAR_VaR*_Net).
        DataKeyMappings =
        [
            // ── Root row ──────────────────────────────────────────────
            new DataKeyMapping { DataKey = "DPG_VAR_Net_Net",                              LabelText = "VaR",                            ValueColumn = ColNet,      RowOrder = 0,  Depth = 0, IsSummary = true  },
            new DataKeyMapping { DataKey = "DPG_VAR_VaR*_Net",                             LabelText = "VaR",                            ValueColumn = ColVarLimit, RowOrder = 0,  Depth = 0, IsSummary = true  },

            // ── Derivatives group ─────────────────────────────────────
            new DataKeyMapping { DataKey = "DPG_VAR_VaR*_HK Trading_HK",                  LabelText = "HK Trading (HK)",                ValueColumn = ColVarLimit, RowOrder = 2,  Depth = 2, IsSummary = false },
            new DataKeyMapping { DataKey = "DPG_VAR_Net_HK Trading_HK",                   LabelText = "HK Trading (HK)",                ValueColumn = ColNet,      RowOrder = 2,  Depth = 2, IsSummary = false },

            new DataKeyMapping { DataKey = "DPG_VAR_Net_LN Trading_LN",                   LabelText = "LN Trading (LN)",                ValueColumn = ColNet,      RowOrder = 3,  Depth = 2, IsSummary = false },
            new DataKeyMapping { DataKey = "DPG_VAR_VaR*_LN Trading_LN",                  LabelText = "LN Trading (LN)",                ValueColumn = ColVarLimit, RowOrder = 3,  Depth = 2, IsSummary = false },

            new DataKeyMapping { DataKey = "DPG_VAR_Net_NY Linear Trading_LATAM",         LabelText = "Linear Trading (LATAM)",         ValueColumn = ColNet,      RowOrder = 4,  Depth = 2, IsSummary = false },
            new DataKeyMapping { DataKey = "DPG_VAR_VaR*_NY Linear Trading_LATAM",        LabelText = "Linear Trading (LATAM)",         ValueColumn = ColVarLimit, RowOrder = 4,  Depth = 2, IsSummary = false },

            new DataKeyMapping { DataKey = "DPG_VAR_Net_NY Linear Trading_NYRates",       LabelText = "Linear Trading (NY Rates)",      ValueColumn = ColNet,      RowOrder = 5,  Depth = 2, IsSummary = false },
            new DataKeyMapping { DataKey = "DPG_VAR_VaR*_NY Linear Trading_NYRates",      LabelText = "Linear Trading (NY Rates)",      ValueColumn = ColVarLimit, RowOrder = 5,  Depth = 2, IsSummary = false },

            new DataKeyMapping { DataKey = "DPG_VAR_Net_NY Non-Linear Trading_NYOption",  LabelText = "Non-Linear Trading (NY Option)", ValueColumn = ColNet,      RowOrder = 6,  Depth = 2, IsSummary = false },
            new DataKeyMapping { DataKey = "DPG_VAR_VaR*_NY Non-Linear Trading_NYOption", LabelText = "Non-Linear Trading (NY Option)", ValueColumn = ColVarLimit, RowOrder = 6,  Depth = 2, IsSummary = false },
        ],
    };

    // ── Data fetching + pivoting ──────────────────────────────────────

    public async Task<IReadOnlyList<ReportRow>> FetchRowsAsync(
        ReportRequest request, CancellationToken ct = default)
    {
        // 1. Build the DataKey IN-list directly from the schema mappings
        //    → no hard-coded DataKey strings anywhere in the query logic
        var schema   = BuildSchema();
        var dataKeys = schema.DataKeyMappings.Select(m => m.DataKey).ToList();

        _logger.LogInformation(
            "VaR: querying {N} DataKeys for Date={D}, RevalType={T}",
            dataKeys.Count, request.ReportDate.ToString("yyyy-MM-dd"), request.RevalType);

        var rawRows = await QueryDataDictionaryAsync(request, dataKeys, ct);

        _logger.LogInformation("VaR: {N} raw rows returned.", rawRows.Count);

        // 2. Pivot raw rows into ReportRows using schema mappings
        return PivotToReportRows(rawRows, schema);
    }

    public Dictionary<string, object?> BuildSummary(IReadOnlyList<ReportRow> rows)
    {
        decimal TotalForColumn(string col) => rows
            .Where(r => !r.Meta.IsSummary)
            .Select(r => r.Values.TryGetValue(col, out var v) && v is decimal d ? d : 0m)
            .Sum();

        return new Dictionary<string, object?>
        {
            ["totalNet"]            = TotalForColumn(ColNet),
            ["limitBreachCount"]    = rows.Count(r => r.Annotations.Flags.ContainsKey("IsLimitBreached")),
            ["negativeNetCount"]    = rows.Count(r => r.Annotations.Flags.ContainsKey("HasNegativeNet")),
            ["highSeverityCount"]   = rows.Count(r => r.Annotations.Severity == "HIGH"),
            ["mediumSeverityCount"] = rows.Count(r => r.Annotations.Severity == "MEDIUM"),
        };
    }

    // ── Private helpers ───────────────────────────────────────────────

    private async Task<List<DataDictionaryRow>> QueryDataDictionaryAsync(
        ReportRequest request, List<string> dataKeys, CancellationToken ct)
    {
        // Use a parameterised IN clause via Dapper's list support
        const string sql = """
            SELECT SystemDate, Site, RevalType, DataKey, Value, ValueTxt, RunTime
            FROM   etl.TRCP1_DataDictionary
            WHERE  SystemDate = @SystemDate
              AND  RevalType  = @RevalType
              AND  DataKey    IN @DataKeys
            ORDER BY DataKey;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var results = await conn.QueryAsync<DataDictionaryRow>(
            new CommandDefinition(sql, new
            {
                SystemDate = request.ReportDate.Date,
                RevalType  = request.RevalType,
                DataKeys   = dataKeys,
            }, cancellationToken: ct));

        return results.ToList();
    }

    /// <summary>
    /// Pivots flat DataDictionaryRows into ReportRows using the schema mappings.
    ///
    /// Algorithm:
    ///   1. Build a lookup: DataKey → its raw Value (from DB)
    ///   2. For each unique LabelText in the mappings (in RowOrder order):
    ///      a. Create one ReportRow with LabelText and Meta from the mapping
    ///      b. For each mapping that shares this LabelText:
    ///           row.Values[mapping.ValueColumn] = lookup[mapping.DataKey]
    ///
    /// Result: one ReportRow per unique label, with values in the correct columns.
    /// </summary>
    private static IReadOnlyList<ReportRow> PivotToReportRows(
        List<DataDictionaryRow> raw,
        ReportSchema schema)
    {
        // Step 1 — build DataKey → Value lookup from DB results
        var valueByKey = raw.ToDictionary(
            r => r.DataKey,
            r => r.Value,
            StringComparer.OrdinalIgnoreCase);

        // Step 2 — group mappings by LabelText, preserving RowOrder
        var groups = schema.DataKeyMappings
            .GroupBy(m => m.LabelText, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g =>
                schema.DataKeyMappings
                    .First(m => m.LabelText.Equals(g.Key, StringComparison.OrdinalIgnoreCase))
                    .RowOrder);

        var result = new List<ReportRow>();

        foreach (var group in groups)
        {
            // Use the first mapping in the group for the row-level metadata
            var representative = group
                .OrderBy(m => m.RowOrder)
                .First();

            var row = new ReportRow
            {
                LabelText = representative.LabelText,
                Meta = new RowMeta
                {
                    Depth     = representative.Depth,
                    IsSummary = representative.IsSummary,
                    RowOrder  = representative.RowOrder,
                },
            };

            // Initialise all value columns to null (renders as NullText in UI)
            foreach (var col in schema.Columns.Where(c => c.ColumnRole == "value"))
                row.Values[col.Key] = null;

            // Fill in each value column from the DB lookup
            foreach (var mapping in group)
            {
                if (valueByKey.TryGetValue(mapping.DataKey, out var val))
                    row.Values[mapping.ValueColumn] = val;
                // If DataKey not found in DB, column stays null → UI shows NullText
            }

            result.Add(row);
        }

        return result.AsReadOnly();
    }
}
