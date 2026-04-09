using ReportApi.Models;

namespace ReportApi.Reports;

/// <summary>
/// Contract every report type must implement.
/// One implementation per report (VaRReportBuilder, PnLReportBuilder, …).
///
/// The generic controller and ReportService call only this interface —
/// they never know which specific report they are serving.
/// </summary>
public interface IReportBuilder
{
    /// <summary>
    /// Unique route identifier for this report.  Case-insensitive.
    /// e.g. "var", "pnl", "risk-summary"
    /// Route: GET /api/v1/reports/{reportId}
    /// </summary>
    string ReportId { get; }

    /// <summary>Human-readable title embedded in the response envelope.</summary>
    string ReportTitle { get; }

    /// <summary>
    /// Valid RevalType values for this report.
    /// The controller validates the incoming revalType against this list.
    /// </summary>
    IReadOnlyList<string> AllowedRevalTypes { get; }

    /// <summary>
    /// Builds the complete schema for this report:
    ///   - Columns      : ordered column definitions (label + value columns)
    ///   - DataKeyMappings : every DataKey → label text → target value column
    ///
    /// The UI reads the schema once and can render the full table without
    /// any hard-coded knowledge of column names or row labels.
    /// </summary>
    ReportSchema BuildSchema();

    /// <summary>
    /// Queries the source table(s) and pivots raw rows into generic ReportRows
    /// using the DataKeyMappings declared in BuildSchema().
    ///
    /// Each ReportRow has:
    ///   - LabelText : from DataKeyMapping.LabelText
    ///   - Values    : keyed by ColumnDescriptor.Key, value from DataDictionaryRow.Value
    ///   - Meta      : depth, isSummary, rowOrder from the mapping
    /// </summary>
    Task<IReadOnlyList<ReportRow>> FetchRowsAsync(
        ReportRequest     request,
        CancellationToken ct = default);

    /// <summary>
    /// Computes optional report-level summary values (grand totals, breach counts, etc.)
    /// rendered as a footer row by the UI.
    /// Return an empty dictionary if no summary is needed.
    /// </summary>
    Dictionary<string, object?> BuildSummary(IReadOnlyList<ReportRow> rows);
}
