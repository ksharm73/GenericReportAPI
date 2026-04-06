using ReportApi.Models;

namespace ReportApi.Reports;

/// <summary>
/// Contract for every report type.
/// Implement this interface once per report (e.g. VaRReportBuilder, PnLReportBuilder).
/// The generic controller calls this interface — it never knows which report it is serving.
/// </summary>
public interface IReportBuilder
{
    /// <summary>
    /// Unique identifier for this report — used as the route segment.
    /// E.g. "var", "pnl", "risk-summary".
    /// </summary>
    string ReportId { get; }

    /// <summary>Human-readable title shown in the response envelope.</summary>
    string ReportTitle { get; }

    /// <summary>Allowed RevalType values for this report (used by the validator).</summary>
    IReadOnlyList<string> AllowedRevalTypes { get; }

    /// <summary>
    /// Returns the ordered column schema for this report.
    /// Called once per request; the result is embedded in the response.
    /// </summary>
    IReadOnlyList<ColumnDescriptor> BuildSchema();

    /// <summary>
    /// Fetches raw data from the DB and maps it into generic ReportRows.
    /// Each row's Columns dictionary must contain keys matching the schema.
    /// </summary>
    Task<IReadOnlyList<ReportRow>> FetchRowsAsync(
        ReportRequest request, CancellationToken ct = default);

    /// <summary>
    /// Optionally computes report-level summary values (e.g. grand total, row counts).
    /// Return an empty dictionary if no summary is needed.
    /// </summary>
    Dictionary<string, object?> BuildSummary(IReadOnlyList<ReportRow> rows);
}
