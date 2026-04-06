using ReportApi.Models;
using ReportApi.Reports;
using ReportApi.Reports.VaR;
using ReportApi.RuleEngine;
using ReportApi.Services;

namespace ReportApi.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        // ── Rule engine (generic, singleton) ─────────────────────────
        services.AddSingleton<IRuleLoader, JsonRuleLoader>();
        services.AddScoped<IRuleEngine, ReportRuleEngine>();

        // ── VaR: report builder + registries ─────────────────────────
        services.AddScoped<IReportBuilder, VaRReportBuilder>();
        services.AddSingleton<IConditionRegistry, VaRConditionRegistry>();
        services.AddSingleton<IActionRegistry,    VaRActionRegistry>();

        // ── To add a new report (e.g. P&L), register here: ───────────
        // services.AddScoped<IReportBuilder, PnLReportBuilder>();
        // services.AddSingleton<IConditionRegistry, PnLConditionRegistry>();
        // services.AddSingleton<IActionRegistry,    PnLActionRegistry>();

        // ── Generic report service (drives all builders) ──────────────
        services.AddScoped<IReportService, ReportService>();

        return services;
    }
}
