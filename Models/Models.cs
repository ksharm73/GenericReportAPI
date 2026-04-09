namespace ReportApi.Models;

// ═══════════════════════════════════════════════════════════════════
//  REQUEST  (shared by all reports)
// ═══════════════════════════════════════════════════════════════════

public record ReportRequest
{
    public DateTime ReportDate { get; init; }
    public string   RevalType  { get; init; } = string.Empty;
}

// ═══════════════════════════════════════════════════════════════════
//  DATA KEY MAPPING
//
//  This is the heart of the generic design.
//  Each entry in the schema's DataKeyMappings answers three questions:
//
//    1. Which DataKey (or prefix) does this map to?
//       e.g. "DPG_VAR_Net_HK Trading_HK"
//
//    2. What label does the UI show in the first (label) column?
//       e.g. "HK Trading (HK)"
//
//    3. Which value-column does the DataKey's numeric Value land in?
//       e.g. "net"  — so Value=362766.60 appears under the Net column
//
//  This way the schema drives the entire UI layout:
//    - The label column renders LabelText
//    - Each other column shows the Value of whichever DataKey maps to it
// ═══════════════════════════════════════════════════════════════════

public class DataKeyMapping
{
    /// <summary>
    /// Exact DataKey value from etl.TRCP1_DataDictionary.
    /// e.g. "DPG_VAR_Net_HK Trading_HK"
    /// </summary>
    public string DataKey { get; set; } = string.Empty;

    /// <summary>
    /// Label shown in the first (label) column of the UI table for this row.
    /// e.g. "HK Trading (HK)"
    /// </summary>
    public string LabelText { get; set; } = string.Empty;

    /// <summary>
    /// The key of the value-column this DataKey's numeric Value is placed under.
    /// Must match a ColumnDescriptor.Key where ColumnRole = "value".
    /// e.g. "net"  →  Value 362766.60 appears in the Net column
    ///      "varLimit" → Value 15000000 appears in the VaR Limit column
    /// </summary>
    public string ValueColumn { get; set; } = string.Empty;

    /// <summary>
    /// Display order of this row within the label column (0-based).
    /// Rows are sorted ascending by this before being returned.
    /// </summary>
    public int RowOrder { get; set; }

    /// <summary>
    /// How deep this label is indented in the hierarchy (0 = root, 1 = group, 2 = leaf).
    /// Used by the UI for indentation styling.
    /// </summary>
    public int Depth { get; set; }

    /// <summary>
    /// True for rollup/parent nodes that aggregate child rows.
    /// The UI may style summary rows differently (bold, background colour, etc.).
    /// </summary>
    public bool IsSummary { get; set; }
}

// ═══════════════════════════════════════════════════════════════════
//  COLUMN DESCRIPTOR
//
//  Describes one column in the UI table.
//  ColumnRole distinguishes the fixed label column from value columns:
//    "label"  → the hierarchy/description column (first column, col B in the image)
//    "value"  → a numeric data column  (col C, D … in the image)
//    "meta"   → structural metadata for the UI, not rendered as a table column
// ═══════════════════════════════════════════════════════════════════

public class ColumnDescriptor
{
    /// <summary>
    /// Unique key.
    /// - For label columns: matched by DataKeyMapping.ValueColumn = n/a (role="label")
    /// - For value columns: matched by DataKeyMapping.ValueColumn
    /// </summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Column header text shown in the UI table.</summary>
    public string Header { get; set; } = string.Empty;

    /// <summary>"label" | "value" | "meta"</summary>
    public string ColumnRole { get; set; } = "value";

    /// <summary>Data type hint: "string" | "number" | "boolean" | "date".</summary>
    public string DataType { get; set; } = "string";

    /// <summary>Display format: "decimal:4", "currency:USD", "percent", "date:yyyy-MM-dd".</summary>
    public string? Format { get; set; }

    /// <summary>Text rendered when the cell value is null (e.g. "None", "–").</summary>
    public string NullText { get; set; } = "None";

    /// <summary>Column render order in the UI table (ascending).</summary>
    public int Order { get; set; }

    /// <summary>Whether the UI should render a sort control on this column.</summary>
    public bool Sortable { get; set; } = true;

    /// <summary>
    /// Optional styling hint for the UI renderer.
    /// Examples: "indent-by-depth", "badge-severity", "text-right", "text-bold"
    /// </summary>
    public string? StyleHint { get; set; }

    /// <summary>Whether this column is always included even when all values are null.</summary>
    public bool IsRequired { get; set; } = true;
}

// ═══════════════════════════════════════════════════════════════════
//  REPORT SCHEMA
//
//  The complete schema for one report type.
//  Contains both the column definitions and the DataKey→label→column mappings.
//  The UI only needs the schema to know how to render the entire table.
// ═══════════════════════════════════════════════════════════════════

public class ReportSchema
{
    /// <summary>Ordered list of columns (label column + value columns).</summary>
    public IReadOnlyList<ColumnDescriptor> Columns { get; set; } = [];

    /// <summary>
    /// Complete mapping from every DataKey to its label text and target value column.
    /// The UI uses this to understand what each row represents.
    /// The API uses this to pivot raw DataDictionary rows into ReportRows.
    /// </summary>
    public IReadOnlyList<DataKeyMapping> DataKeyMappings { get; set; } = [];
}

// ═══════════════════════════════════════════════════════════════════
//  REPORT ROW
//
//  One row in the rendered table.
//  - LabelText  : text displayed in the label column
//  - Values     : key = ColumnDescriptor.Key, value = the cell value for that column
//  - Annotations: rule-engine outputs (severity, messages, flags)
//  - Meta       : structural data for UI rendering (depth, isSummary, rowOrder)
// ═══════════════════════════════════════════════════════════════════

public class ReportRow
{
    /// <summary>
    /// Text shown in the label column (col B in the image).
    /// e.g. "HK Trading (HK)", "LN Trading (LN)", "VaR"
    /// </summary>
    public string LabelText { get; set; } = string.Empty;

    /// <summary>
    /// Cell values keyed by ColumnDescriptor.Key.
    /// Only value-column keys appear here (role = "value").
    /// null = the DataKey had no data → UI renders NullText.
    /// </summary>
    public Dictionary<string, object?> Values { get; set; }
        = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Rule-engine annotations for this row.</summary>
    public RowAnnotations Annotations { get; set; } = new();

    /// <summary>Structural metadata used by the UI for indentation and styling.</summary>
    public RowMeta Meta { get; set; } = new();
}

public class RowAnnotations
{
    /// <summary>"HIGH" | "MEDIUM" | "LOW" | null — drives row highlight colour.</summary>
    public string? Severity { get; set; }

    /// <summary>Human-readable messages from every rule that fired on this row.</summary>
    public List<string> RuleMessages { get; set; } = [];

    /// <summary>Names of every rule that fired (for audit/debugging).</summary>
    public List<string> FiredRules { get; set; } = [];

    /// <summary>Named boolean flags set by rule actions.</summary>
    public Dictionary<string, object?> Flags { get; set; }
        = new(StringComparer.OrdinalIgnoreCase);
}

public class RowMeta
{
    /// <summary>Indentation depth (0 = root, 1 = group, 2 = leaf).</summary>
    public int  Depth     { get; set; }

    /// <summary>True for rollup/parent rows with no direct data values.</summary>
    public bool IsSummary { get; set; }

    /// <summary>Original row ordering index from the DataKeyMapping.</summary>
    public int  RowOrder  { get; set; }
}

// ═══════════════════════════════════════════════════════════════════
//  REPORT RESPONSE  (universal envelope for all report types)
// ═══════════════════════════════════════════════════════════════════

public record ReportResponse
{
    public bool     Success     { get; init; }
    public string   Message     { get; init; } = string.Empty;
    public string   ReportId    { get; init; } = string.Empty;
    public string   ReportTitle { get; init; } = string.Empty;
    public DateTime ReportDate  { get; init; }
    public string   RevalType   { get; init; } = string.Empty;

    /// <summary>
    /// Full schema: column definitions + DataKey→label→column mappings.
    /// The UI reads this once and can render the table completely dynamically.
    /// </summary>
    public ReportSchema Schema { get; init; } = new();

    /// <summary>
    /// Ordered rows ready for direct table rendering.
    /// Row order matches DataKeyMapping.RowOrder ascending.
    /// </summary>
    public IReadOnlyList<ReportRow> Rows { get; init; } = [];

    /// <summary>Report-level summary/footer values (e.g. grand totals).</summary>
    public Dictionary<string, object?> Summary { get; init; } = [];

    public int      TotalRows    { get; init; }
    public int      RulesApplied { get; init; }
    public DateTime GeneratedAt  { get; init; } = DateTime.UtcNow;
}

// ═══════════════════════════════════════════════════════════════════
//  ERROR RESPONSE
// ═══════════════════════════════════════════════════════════════════

public record ApiErrorResponse
{
    public string                TraceId    { get; init; } = string.Empty;
    public int                   StatusCode { get; init; }
    public string                Message    { get; init; } = string.Empty;
    public IReadOnlyList<string> Errors     { get; init; } = [];
    public DateTime              Timestamp  { get; init; } = DateTime.UtcNow;
}

// ═══════════════════════════════════════════════════════════════════
//  RULE ENGINE MODELS
// ═══════════════════════════════════════════════════════════════════

public class RuleSet
{
    public List<RuleDefinition> Rules { get; set; } = [];
}

public class RuleDefinition
{
    public string Name        { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool   IsActive    { get; set; } = true;
    public int    Priority    { get; set; }

    /// <summary>Name of a registered C# condition function: (ReportRow, RuleContext) → bool</summary>
    public string ConditionFn { get; set; } = string.Empty;

    /// <summary>Name of a registered C# action function: (ReportRow, params) → void</summary>
    public string ActionFn    { get; set; } = string.Empty;

    public Dictionary<string, string> ActionParameters { get; set; } = [];
}

/// <summary>
/// Immutable snapshot of the full report passed to every condition function.
/// Enables cross-row conditions (e.g. "is this the maximum value in the report?").
/// </summary>
public record RuleContext(
    string                   ReportId,
    DateTime                 ReportDate,
    string                   RevalType,
    IReadOnlyList<ReportRow> AllRows
);

public class RuleEngineResult
{
    public int          TotalRulesEvaluated { get; set; }
    public int          RulesFired          { get; set; }
    public List<string> FiredRuleNames      { get; set; } = [];
}

// ═══════════════════════════════════════════════════════════════════
//  RAW DB ROW  (etl.TRCP1_DataDictionary)
// ═══════════════════════════════════════════════════════════════════

public class DataDictionaryRow
{
    public DateTime SystemDate { get; set; }
    public string   Site       { get; set; } = string.Empty;
    public string   RevalType  { get; set; } = string.Empty;
    public string   DataKey    { get; set; } = string.Empty;
    public decimal? Value      { get; set; }
    public string?  ValueTxt   { get; set; }
    public DateTime RunTime    { get; set; }
}
