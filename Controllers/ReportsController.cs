using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using ReportApi.Models;
using ReportApi.Reports;
using ReportApi.Services;

namespace ReportApi.Controllers;

/// <summary>
/// Single generic controller that serves ALL report types.
/// Route: /api/v1/reports/{reportId}
///
/// reportId corresponds to IReportBuilder.ReportId:
///   /api/v1/reports/var        → VaR Hierarchy Report
///   /api/v1/reports/pnl        → (future) P&amp;L Report
///   /api/v1/reports/risk-summary → (future) Risk Summary Report
///
/// The response envelope is always the same shape (ReportResponse).
/// The UI reads response.schema to know what columns to render.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
[Produces("application/json")]
public class ReportsController : ControllerBase
{
    private readonly IReportService _service;
    private readonly IEnumerable<IReportBuilder> _builders;
    private readonly ILogger<ReportsController> _logger;

    public ReportsController(
        IReportService service,
        IEnumerable<IReportBuilder> builders,
        ILogger<ReportsController> logger)
    {
        _service  = service;
        _builders = builders;
        _logger   = logger;
    }

    // ── GET /api/v1/reports/{reportId}?reportDate=...&revalType=... ───

    /// <summary>
    /// Generates a report by ID.  The response schema field describes the columns dynamically.
    /// </summary>
    /// <param name="reportId">Report identifier (e.g. "var", "pnl"). Case-insensitive.</param>
    /// <param name="reportDate">Report date — maps to SystemDate in the source table.</param>
    /// <param name="revalType">Revaluation type (e.g. EOD, INTRADAY). Case-insensitive.</param>
    [HttpGet("{reportId}")]
    [ProducesResponseType(typeof(ReportResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetReport(
        [FromRoute] string reportId,
        [FromQuery] DateTime reportDate,
        [FromQuery] string revalType,
        CancellationToken ct)
    {
        var (builder, error) = Resolve(reportId, revalType);
        if (error is not null) return error;

        var request = new ReportRequest { ReportDate = reportDate, RevalType = revalType };
        var validation = ValidateRequest(request, builder!);
        if (validation is not null) return validation;

        var response = await _service.GetReportAsync(reportId, request, ct);
        return Ok(response);
    }

    // ── POST /api/v1/reports/{reportId} ──────────────────────────────

    /// <summary>POST variant — same behaviour, parameters supplied in JSON body.</summary>
    [HttpPost("{reportId}")]
    [ProducesResponseType(typeof(ReportResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetReportPost(
        [FromRoute] string reportId,
        [FromBody]  ReportRequest request,
        CancellationToken ct)
    {
        var (builder, error) = Resolve(reportId, request.RevalType);
        if (error is not null) return error;

        var validation = ValidateRequest(request, builder!);
        if (validation is not null) return validation;

        var response = await _service.GetReportAsync(reportId, request, ct);
        return Ok(response);
    }

    // ── GET /api/v1/reports ───────────────────────────────────────────

    /// <summary>Lists all available report IDs and their allowed RevalTypes.</summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult ListReports() =>
        Ok(_builders.Select(b => new
        {
            reportId          = b.ReportId,
            reportTitle       = b.ReportTitle,
            allowedRevalTypes = b.AllowedRevalTypes,
        }));

    // ── Helpers ───────────────────────────────────────────────────────

    private (IReportBuilder? builder, IActionResult? error) Resolve(
        string reportId, string revalType)
    {
        var builder = _builders.FirstOrDefault(
            b => b.ReportId.Equals(reportId, StringComparison.OrdinalIgnoreCase));

        if (builder is null)
        {
            _logger.LogWarning("Report '{Id}' not found.", reportId);
            return (null, NotFound(new ApiErrorResponse
            {
                TraceId    = HttpContext.TraceIdentifier,
                StatusCode = StatusCodes.Status404NotFound,
                Message    = $"Report '{reportId}' is not registered. " +
                             $"Available reports: {string.Join(", ", _builders.Select(b => b.ReportId))}."
            }));
        }

        return (builder, null);
    }

    private IActionResult? ValidateRequest(ReportRequest request, IReportBuilder builder)
    {
        var errors = new List<string>();

        if (request.ReportDate == default)
            errors.Add("reportDate is required.");

        if (request.ReportDate.Date > DateTime.UtcNow.Date.AddDays(1))
            errors.Add("reportDate cannot be in the future.");

        if (string.IsNullOrWhiteSpace(request.RevalType))
            errors.Add("revalType is required.");
        else if (!builder.AllowedRevalTypes.Contains(
            request.RevalType.ToUpperInvariant(), StringComparer.OrdinalIgnoreCase))
        {
            errors.Add(
                $"revalType '{request.RevalType}' is not valid for report '{builder.ReportId}'. " +
                $"Allowed: {string.Join(", ", builder.AllowedRevalTypes)}.");
        }

        if (errors.Count == 0) return null;

        _logger.LogWarning("Validation failed: {E}", string.Join("; ", errors));

        return BadRequest(new ApiErrorResponse
        {
            TraceId    = HttpContext.TraceIdentifier,
            StatusCode = StatusCodes.Status400BadRequest,
            Message    = "One or more validation errors occurred.",
            Errors     = errors.AsReadOnly()
        });
    }
}
