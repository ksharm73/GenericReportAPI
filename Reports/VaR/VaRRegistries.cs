using ReportApi.Models;
using ReportApi.RuleEngine;

namespace ReportApi.Reports.VaR;

// ════════════════════════════════════════════════════════════════════
//  VaR CONDITION REGISTRY
//  Conditions operate on row.Values[columnKey] — the same keys
//  declared in VaRReportBuilder's schema.
// ════════════════════════════════════════════════════════════════════

public class VaRConditionRegistry : BaseConditionRegistry
{
    private const string ColNet      = "net";
    private const string ColVarLimit = "varLimit";

    public VaRConditionRegistry(ILogger<VaRConditionRegistry> logger) : base(logger) { }

    protected override IEnumerable<KeyValuePair<string, Func<ReportRow, RuleContext, bool>>>
        DomainConditions =>
    [
        // ── Net vs VaR Limit ─────────────────────────────────────────
        new("IsLimitBreached", (row, _) =>
        {
            var net   = GetValue(row, ColNet);
            var limit = GetValue(row, ColVarLimit);
            return net.HasValue && limit.HasValue && net.Value > limit.Value;
        }),

        // ── Sign / magnitude checks ──────────────────────────────────
        new("IsNetNegative", (row, _) =>
        {
            var net = GetValue(row, ColNet);
            return net.HasValue && net.Value < 0m;
        }),

        new("IsNetAbove5M", (row, _) =>
        {
            var net = GetValue(row, ColNet);
            return net.HasValue && net.Value > 5_000_000m;
        }),

        new("IsNetAbove1M", (row, _) =>
        {
            var net = GetValue(row, ColNet);
            return net.HasValue && net.Value > 1_000_000m;
        }),

        // ── Missing limit on a leaf row ──────────────────────────────
        new("IsLeafWithNoLimit", (row, _) =>
            !row.Meta.IsSummary &&
            !GetValue(row, ColVarLimit).HasValue),

        // ── Cross-row: this row has the maximum Net in the report ────
        new("IsMaxNetInReport", (row, ctx) =>
        {
            var thisNet = GetValue(row, ColNet);
            if (!thisNet.HasValue) return false;

            var maxNet = ctx.AllRows
                .Select(r => GetValue(r, ColNet))
                .Where(v => v.HasValue)
                .Max(v => v!.Value);

            return thisNet.Value == maxNet;
        }),
    ];

    // Helper: safely reads a decimal? from row.Values
    private static decimal? GetValue(ReportRow row, string key) =>
        row.Values.TryGetValue(key, out var v) && v is decimal d ? d : (decimal?)null;
}

// ════════════════════════════════════════════════════════════════════
//  VaR ACTION REGISTRY
//  Actions write into row.Annotations (flags, severity, messages).
//  They never write directly into row.Values — data columns are
//  populated by the builder, annotations by the rule engine.
// ════════════════════════════════════════════════════════════════════

public class VaRActionRegistry : BaseActionRegistry
{
    public VaRActionRegistry(ILogger<VaRActionRegistry> logger) : base(logger) { }

    protected override IEnumerable<KeyValuePair<string, Action<ReportRow, Dictionary<string, string>>>>
        DomainActions =>
    [
        // Sets IsLimitBreached flag + escalates severity
        new("SetLimitBreached", (row, p) =>
        {
            row.Annotations.Flags["IsLimitBreached"] = true;
            SetSeverity(row, p);
            AddMessage(row, p);
        }),

        // Sets HasNegativeNet flag + escalates severity
        new("SetNegativeNet", (row, p) =>
        {
            row.Annotations.Flags["HasNegativeNet"] = true;
            SetSeverity(row, p);
            AddMessage(row, p);
        }),
    ];
}
