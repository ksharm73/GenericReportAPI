using System.Text.Json.Serialization;

namespace ReportApi.Models;

// ═══════════════════════════════════════════════════════════════════
//  GENERIC REQUEST
//  All reports share the same two parameters.
// ═══════════════════════════════════════════════════════════════════

public record ReportRequest
{
    public DateTime ReportDate { get; init; }
    public string   RevalType  { get; init; } = string.Empty;
}

// ═══════════════════════════════════════════════════════════════════
//  COLUMN DESCRIPTOR
//  Tells the UI what columns exist, their type, and how to render them.
//  The UI never needs to hard-code column names.
// ═══════════════════════════════════════════════════════════════════

public class ColumnDescriptor
{
    /// <summary>Machine key — matches the key used in ReportRow.Columns.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Human-readable header shown in the table.</summary>
    public string Header { get; set; } = string.Empty;

    /// <summary>Data type hint for the UI: "string" | "number" | "boolean" | "date".</summary>
    public string DataType { get; set; } = "string";

    /// <summary>Display format hint: "decimal:2" | "currency:USD" | "percent" | "date:yyyy-MM-dd" etc.</summary>
    public string? Format { get; set; }

    /// <summary>Null display text (e.g. "None", "–", "N/A").</summary>
    public string NullText { get; set; } = "None";

    /// <summary>Column is always present in the schema even when all values are null.</summary>
    public bool IsRequired { get; set; } = true;

    /// <summary>Used by the UI for column ordering in the table.</summary>
    public int Order { get; set; }

    /// <summary>Whether the UI should allow sorting by this column.</summary>
    public bool Sortable { get; set; } = true;

    /// <summary>
    /// Optional style hint for the UI: "indent-{depth}" for hierarchy columns,
    /// "badge-severity" for severity columns, etc.
    /// </summary>
    public string? StyleHint { get; set; }
}

// ═══════════════════════════════════════════════════════════════════
//  REPORT ROW
//  One row in the report.  Columns is a key-value bag; keys match
//  ColumnDescriptor.Key values declared in the schema.
//  Annotations are rule-engine outputs applied to the whole row.
// ═══════════════════════════════════════════════════════════════════

public class ReportRow
{
    /// <summary>
    /// All data columns for this row as an ordered key-value dictionary.
    /// Keys match the ColumnDescriptor.Key values in the report schema.
    /// Values are primitives: string, decimal?, bool?, DateTime? — serialised as JSON primitives.
    /// </summary>
    public Dictionary<string, object?> Columns { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Row-level annotations injected by the rule engine.
    /// These are separate from data columns so the UI can treat them uniformly
    /// (e.g. highlight entire row by severity, show tooltip from messages).
    /// </summary>
    public RowAnnotations Annotations { get; set; } = new();
}

public class RowAnnotations
{
    /// <summary>"HIGH" | "MEDIUM" | "LOW" | null.  Drives row highlight colour in the UI.</summary>
    public string? Severity { get; set; }

    /// <summary>Human-readable messages from every rule that fired on this row.</summary>
    public List<string> RuleMessages { get; set; } = [];

    /// <summary>Names of every rule that fired on this row (for debugging/audit).</summary>
    public List<string> FiredRules { get; set; } = [];

    /// <summary>Arbitrary key-value flags set by rule actions (e.g. IsLimitBreached=true).</summary>
    public Dictionary<string, object?> Flags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

// ═══════════════════════════════════════════════════════════════════
//  GENERIC REPORT RESPONSE
//  This single shape is returned by every report endpoint.
//  The UI reads Schema to know the columns, then renders Rows.
// ═══════════════════════════════════════════════════════════════════

public record ReportResponse
{
    // ── Envelope ─────────────────────────────────────────────────────
    public bool     Success      { get; init; }
    public string   Message      { get; init; } = string.Empty;

    // ── Report identity ───────────────────────────────────────────────
    public string   ReportId     { get; init; } = string.Empty;   // e.g. "VaR", "PnL", "Risk"
    public string   ReportTitle  { get; init; } = string.Empty;
    public DateTime ReportDate   { get; init; }
    public string   RevalType    { get; init; } = string.Empty;

    // ── Schema: tells the UI what columns exist ───────────────────────
    /// <summary>
    /// Ordered list of column descriptors.  The UI should render columns in
    /// this order and use these descriptors for headers, types, and formatting.
    /// </summary>
    public IReadOnlyList<ColumnDescriptor> Schema { get; init; } = [];

    // ── Data ──────────────────────────────────────────────────────────
    /// <summary>
    /// Flat, ordered list of rows.  Each row.Columns bag contains only the
    /// keys declared in Schema — the UI can iterate Schema to build table cells.
    /// </summary>
    public IReadOnlyList<ReportRow> Rows { get; init; } = [];

    // ── Summary ───────────────────────────────────────────────────────
    public int  TotalRows    { get; init; }
    public int  RulesApplied { get; init; }

    /// <summary>Report-level summary values (e.g. totals, counts) for a footer row.</summary>
    public Dictionary<string, object?> Summary { get; init; } = [];

    public DateTime GeneratedAt { get; init; } = DateTime.UtcNow;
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

/// <summary>
/// One rule stored in rules.json.
/// conditionFn → name of a registered C# function: (ReportRow, RuleContext) → bool
/// actionFn    → name of a registered C# method:   (ReportRow, params)      → void
/// </summary>
public class RuleDefinition
{
    public string Name        { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool   IsActive    { get; set; } = true;
    public int    Priority    { get; set; }
    public string ConditionFn { get; set; } = string.Empty;
    public string ActionFn    { get; set; } = string.Empty;
    public Dictionary<string, string> ActionParameters { get; set; } = [];
}

/// <summary>
/// Immutable snapshot of the whole report passed into every condition function.
/// Allows cross-row conditions (e.g. "is this the max value in the report?").
/// </summary>
public record RuleContext(
    string                    ReportId,
    DateTime                  ReportDate,
    string                    RevalType,
    IReadOnlyList<ReportRow>  AllRows
);

public class RuleEngineResult
{
    public int          TotalRulesEvaluated { get; set; }
    public int          RulesFired          { get; set; }
    public List<string> FiredRuleNames      { get; set; } = [];
}

// ═══════════════════════════════════════════════════════════════════
//  RAW DB ROW (etl.TRCP1_DataDictionary — unchanged)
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
