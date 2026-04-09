using ReportApi.Reports;
using ReportApi.Reports.VaR;
using ReportApi.RuleEngine;
using ReportApi.Services;

namespace ReportApi.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        // ── Rule engine ───────────────────────────────────────────────
        services.AddSingleton<IRuleLoader, JsonRuleLoader>();
        services.AddScoped<IRuleEngine, ReportRuleEngine>();

        // ── VaR report ────────────────────────────────────────────────
        services.AddScoped<IReportBuilder, VaRReportBuilder>();
        services.AddSingleton<IConditionRegistry, VaRConditionRegistry>();
        services.AddSingleton<IActionRegistry,    VaRActionRegistry>();

        // ── Add new reports here, e.g.: ───────────────────────────────
        // services.AddScoped<IReportBuilder, PnLReportBuilder>();
        // services.AddSingleton<IConditionRegistry, PnLConditionRegistry>();
        // services.AddSingleton<IActionRegistry,    PnLActionRegistry>();

        // ── Generic orchestration service ─────────────────────────────
        services.AddScoped<IReportService, ReportService>();

        return services;
    }
}
