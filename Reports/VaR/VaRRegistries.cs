using ReportApi.Models;
using ReportApi.RuleEngine;
using ReportApi.Reports.VaR;

namespace ReportApi.Reports.VaR;

// ════════════════════════════════════════════════════════════════════
//  VaR CONDITION REGISTRY
//  Adds VaR-specific conditions on top of the universal base.
// ════════════════════════════════════════════════════════════════════

public class VaRConditionRegistry : BaseConditionRegistry
{
    public VaRConditionRegistry(ILogger<VaRConditionRegistry> logger) : base(logger) { }

    protected override IEnumerable<KeyValuePair<string, Func<ReportRow, RuleContext, bool>>>
        DomainConditions =>
    [
        // Net > VaRLimit (both non-null)
        new("IsLimitBreached", (row, _) =>
        {
            var net   = GetColumnDecimal(row, VaRReportBuilder.ColNet);
            var limit = GetColumnDecimal(row, VaRReportBuilder.ColVaRLimit);
            return row.Columns.TryGetValue(VaRReportBuilder.ColNet,      out var n) && n is not null
                && row.Columns.TryGetValue(VaRReportBuilder.ColVaRLimit, out var l) && l is not null
                && net > limit;
        }),

        // Net < 0
        new("IsNetNegative", (row, _) =>
        {
            if (!row.Columns.TryGetValue(VaRReportBuilder.ColNet, out var v) || v is null)
                return false;
            return GetColumnDecimal(row, VaRReportBuilder.ColNet) < 0m;
        }),

        // Net > 5,000,000
        new("IsNetAbove5M", (row, _) =>
        {
            if (!row.Columns.TryGetValue(VaRReportBuilder.ColNet, out var v) || v is null)
                return false;
            return GetColumnDecimal(row, VaRReportBuilder.ColNet) > 5_000_000m;
        }),

        // Net > 1,000,000
        new("IsNetAbove1M", (row, _) =>
        {
            if (!row.Columns.TryGetValue(VaRReportBuilder.ColNet, out var v) || v is null)
                return false;
            return GetColumnDecimal(row, VaRReportBuilder.ColNet) > 1_000_000m;
        }),

        // No VaRLimit set and not a summary node
        new("IsLeafWithNoLimit", (row, _) =>
        {
            var isSummary = row.Columns.TryGetValue("isSummary", out var s) && s is true;
            var hasLimit  = row.Columns.TryGetValue(VaRReportBuilder.ColVaRLimit, out var l) && l is not null;
            return !isSummary && !hasLimit;
        }),

        // True when this row's Net equals the report-wide maximum
        new("IsMaxNetInReport", (row, ctx) =>
        {
            if (!row.Columns.TryGetValue(VaRReportBuilder.ColNet, out var v) || v is null)
                return false;
            var thisNet = GetColumnDecimal(row, VaRReportBuilder.ColNet);
            var maxNet  = ctx.AllRows
                .Where(r => r.Columns.TryGetValue(VaRReportBuilder.ColNet, out var rv) && rv is not null)
                .Max(r => GetColumnDecimalStatic(r, VaRReportBuilder.ColNet));
            return thisNet == maxNet;
        }),
    ];

    // Static helper for use in lambda (can't use instance methods in static lambdas)
    private static decimal GetColumnDecimalStatic(ReportRow row, string key)
    {
        if (!row.Columns.TryGetValue(key, out var raw) || raw is null) return 0m;
        return raw is decimal d ? d : Convert.ToDecimal(raw);
    }
}

// ════════════════════════════════════════════════════════════════════
//  VaR ACTION REGISTRY
//  Adds VaR-specific actions on top of the universal base.
// ════════════════════════════════════════════════════════════════════

public class VaRActionRegistry : BaseActionRegistry
{
    public VaRActionRegistry(ILogger<VaRActionRegistry> logger) : base(logger) { }

    protected override IEnumerable<KeyValuePair<string, Action<ReportRow, Dictionary<string, string>>>>
        DomainActions =>
    [
        // Flag: Net breaches VaRLimit
        new("SetLimitBreached", (row, p) =>
        {
            row.Annotations.Flags["IsLimitBreached"] = true;
            SetSeverity(row, p);
            AddMessage(row, p);
        }),

        // Flag: Net is negative
        new("SetNegativeNet", (row, p) =>
        {
            row.Annotations.Flags["HasNegativeNet"] = true;
            SetSeverity(row, p);
            AddMessage(row, p);
        }),
    ];
}
