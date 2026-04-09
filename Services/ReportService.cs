using ReportApi.Models;
using ReportApi.Reports;
using ReportApi.RuleEngine;

namespace ReportApi.Services;

public interface IReportService
{
    Task<ReportResponse> GetReportAsync(
        string            reportId,
        ReportRequest     request,
        CancellationToken ct = default);
}

/// <summary>
/// Single generic service that drives any registered IReportBuilder
/// through the rule engine and returns a uniform ReportResponse.
///
/// To add a new report type: register a new IReportBuilder — no changes here.
/// </summary>
public class ReportService : IReportService
{
    private readonly IReadOnlyDictionary<string, IReportBuilder> _builders;
    private readonly IRuleEngine  _ruleEngine;
    private readonly ILogger<ReportService> _logger;

    public ReportService(
        IEnumerable<IReportBuilder> builders,
        IRuleEngine ruleEngine,
        ILogger<ReportService> logger)
    {
        _builders   = builders.ToDictionary(b => b.ReportId, StringComparer.OrdinalIgnoreCase);
        _ruleEngine = ruleEngine;
        _logger     = logger;
    }

    public async Task<ReportResponse> GetReportAsync(
        string reportId, ReportRequest request, CancellationToken ct = default)
    {
        if (!_builders.TryGetValue(reportId, out var builder))
            throw new KeyNotFoundException(
                $"No report builder registered for reportId '{reportId}'.");

        _logger.LogInformation(
            "Report '{Id}': Date={D}, RevalType={T}",
            reportId, request.ReportDate.ToString("yyyy-MM-dd"), request.RevalType);

        // 1. Schema (columns + DataKey mappings)
        var schema = builder.BuildSchema();

        // 2. Fetch rows — already pivoted into ReportRows by the builder
        var rows = await builder.FetchRowsAsync(request, ct);

        if (rows.Count == 0)
        {
            _logger.LogWarning("Report '{Id}': no data found.", reportId);
            return EmptyResponse(builder, request, schema);
        }

        // 3. Build an immutable RuleContext shared across all row evaluations
        //    AllRows lets cross-row conditions (e.g. IsMaxNetInReport) work correctly
        var context = new RuleContext(
            ReportId:   reportId,
            ReportDate: request.ReportDate,
            RevalType:  request.RevalType,
            AllRows:    rows);

        // 4. Apply the rule engine to every row
        int totalFired = 0;
        foreach (var row in rows)
        {
            var result = await _ruleEngine.ApplyRulesAsync(row, context, ct);
            totalFired += result.RulesFired;
        }

        // 5. Build optional summary footer
        var summary = builder.BuildSummary(rows);

        _logger.LogInformation(
            "Report '{Id}': Rows={R}, RulesFired={F}.", reportId, rows.Count, totalFired);

        return new ReportResponse
        {
            Success      = true,
            Message      = $"{builder.ReportTitle} generated successfully.",
            ReportId     = reportId,
            ReportTitle  = builder.ReportTitle,
            ReportDate   = request.ReportDate,
            RevalType    = request.RevalType,
            Schema       = schema,
            Rows         = rows,
            TotalRows    = rows.Count,
            RulesApplied = totalFired,
            Summary      = summary,
        };
    }

    private static ReportResponse EmptyResponse(
        IReportBuilder builder, ReportRequest request, ReportSchema schema) => new()
    {
        Success     = true,
        Message     = "No records found for the specified parameters.",
        ReportId    = builder.ReportId,
        ReportTitle = builder.ReportTitle,
        ReportDate  = request.ReportDate,
        RevalType   = request.RevalType,
        Schema      = schema,
        Rows        = [],
        TotalRows   = 0,
        RulesApplied= 0,
    };
}
