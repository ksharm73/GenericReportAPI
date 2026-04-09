using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using ReportApi.Models;

namespace ReportApi.RuleEngine;

// ════════════════════════════════════════════════════════════════════
//  INTERFACES
// ════════════════════════════════════════════════════════════════════

public interface IRuleEngine
{
    Task<RuleEngineResult> ApplyRulesAsync(
        ReportRow         row,
        RuleContext        context,
        CancellationToken  ct = default);
}

public interface IRuleLoader
{
    Task<RuleSet> LoadRulesAsync(CancellationToken ct = default);
}

public interface IConditionRegistry
{
    bool Evaluate(string conditionFn, ReportRow row, RuleContext context);
    IReadOnlyList<string> RegisteredConditions { get; }
}

public interface IActionRegistry
{
    void Execute(string actionFn, ReportRow row, Dictionary<string, string> parameters);
    IReadOnlyList<string> RegisteredActions { get; }
}

// ════════════════════════════════════════════════════════════════════
//  RULE LOADER
// ════════════════════════════════════════════════════════════════════

public class JsonRuleLoader : IRuleLoader
{
    private const string CacheKey = "RuleEngine_Rules";

    private readonly string        _rulesFilePath;
    private readonly bool          _enableCaching;
    private readonly int           _cacheDurationMinutes;
    private readonly IMemoryCache  _cache;
    private readonly ILogger<JsonRuleLoader> _logger;

    public JsonRuleLoader(IConfiguration config, IMemoryCache cache, ILogger<JsonRuleLoader> logger)
    {
        _rulesFilePath        = config["RuleEngine:RulesFilePath"] ?? "rules.json";
        _enableCaching        = bool.Parse(config["RuleEngine:EnableCaching"] ?? "true");
        _cacheDurationMinutes = int.Parse(config["RuleEngine:CacheDurationMinutes"] ?? "60");
        _cache  = cache;
        _logger = logger;
    }

    public async Task<RuleSet> LoadRulesAsync(CancellationToken ct = default)
    {
        if (_enableCaching && _cache.TryGetValue(CacheKey, out RuleSet? cached) && cached is not null)
        {
            _logger.LogDebug("Rules loaded from cache.");
            return cached;
        }

        if (!File.Exists(_rulesFilePath))
            throw new FileNotFoundException($"Rules file not found at: {_rulesFilePath}");

        var json = await File.ReadAllTextAsync(_rulesFilePath, ct);
        var ruleSet = JsonSerializer.Deserialize<RuleSet>(json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Failed to deserialise rules.json.");

        if (_enableCaching)
        {
            _cache.Set(CacheKey, ruleSet, TimeSpan.FromMinutes(_cacheDurationMinutes));
            _logger.LogInformation("Rules cached for {M} minutes.", _cacheDurationMinutes);
        }

        _logger.LogInformation("Loaded {N} rules from '{P}'.", ruleSet.Rules.Count, _rulesFilePath);
        return ruleSet;
    }
}

// ════════════════════════════════════════════════════════════════════
//  BASE CONDITION REGISTRY
//  Universal conditions that work on any ReportRow via row.Values,
//  row.Meta, and row.Annotations.
//  Domain registries inherit and add report-specific conditions.
// ════════════════════════════════════════════════════════════════════

public abstract class BaseConditionRegistry : IConditionRegistry
{
    private readonly Dictionary<string, Func<ReportRow, RuleContext, bool>> _conditions;
    private readonly ILogger _logger;

    protected BaseConditionRegistry(ILogger logger)
    {
        _logger = logger;

        _conditions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["FlagIsTrue"] = (row, _) =>
                row.Annotations.Flags.TryGetValue("flag", out var f) && f is true,

            ["HasAnySeverity"] = (row, _) =>
                row.Annotations.Severity is not null,

            ["SeverityIsHigh"] = (row, _) =>
                row.Annotations.Severity == "HIGH",

            ["IsSummaryRow"] = (row, _) =>
                row.Meta.IsSummary,

            ["IsLeafRow"] = (row, _) =>
                !row.Meta.IsSummary,
        };

        foreach (var (key, fn) in DomainConditions)
            _conditions[key] = fn;
    }

    protected abstract IEnumerable<KeyValuePair<string, Func<ReportRow, RuleContext, bool>>>
        DomainConditions { get; }

    public IReadOnlyList<string> RegisteredConditions =>
        _conditions.Keys.OrderBy(k => k).ToList().AsReadOnly();

    public bool Evaluate(string conditionFn, ReportRow row, RuleContext context)
    {
        if (!_conditions.TryGetValue(conditionFn, out var fn))
        {
            _logger.LogWarning("Condition '{Fn}' is not registered.", conditionFn);
            return false;
        }
        try   { return fn(row, context); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in condition '{Fn}'.", conditionFn);
            return false;
        }
    }
}

// ════════════════════════════════════════════════════════════════════
//  BASE ACTION REGISTRY
//  Universal actions that write to row.Annotations only.
//  row.Values is written only by the IReportBuilder, never by actions.
// ════════════════════════════════════════════════════════════════════

public abstract class BaseActionRegistry : IActionRegistry
{
    private static readonly Dictionary<string, int> SeverityRank =
        new(StringComparer.OrdinalIgnoreCase) { ["LOW"] = 1, ["MEDIUM"] = 2, ["HIGH"] = 3 };

    private readonly Dictionary<string, Action<ReportRow, Dictionary<string, string>>> _actions;
    private readonly ILogger _logger;

    protected BaseActionRegistry(ILogger logger)
    {
        _logger = logger;

        _actions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["EscalateSeverity"] = (row, p) =>
            {
                SetSeverity(row, p);
                AddMessage(row, p);
            },

            ["SetFlag"] = (row, p) =>
            {
                if (p.TryGetValue("flagKey", out var key) && !string.IsNullOrEmpty(key))
                    row.Annotations.Flags[key] = true;
                AddMessage(row, p);
            },

            ["AddInfo"] = (row, p) => AddMessage(row, p),
        };

        foreach (var (key, fn) in DomainActions)
            _actions[key] = fn;
    }

    protected abstract IEnumerable<KeyValuePair<string, Action<ReportRow, Dictionary<string, string>>>>
        DomainActions { get; }

    public IReadOnlyList<string> RegisteredActions =>
        _actions.Keys.OrderBy(k => k).ToList().AsReadOnly();

    public void Execute(string actionFn, ReportRow row, Dictionary<string, string> parameters)
    {
        if (!_actions.TryGetValue(actionFn, out var action))
        {
            _logger.LogWarning("Action '{Fn}' is not registered.", actionFn);
            return;
        }
        try   { action(row, parameters); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in action '{Fn}'.", actionFn);
        }
    }

    protected static void SetSeverity(ReportRow row, Dictionary<string, string> p)
    {
        if (!p.TryGetValue("severity", out var newSev) || string.IsNullOrEmpty(newSev)) return;
        var current = row.Annotations.Severity is not null
            && SeverityRank.TryGetValue(row.Annotations.Severity, out var cr) ? cr : 0;
        if (SeverityRank.TryGetValue(newSev, out var nr) && nr > current)
            row.Annotations.Severity = newSev.ToUpperInvariant();
    }

    protected static void AddMessage(ReportRow row, Dictionary<string, string> p)
    {
        if (p.TryGetValue("message", out var msg) && !string.IsNullOrEmpty(msg))
            row.Annotations.RuleMessages.Add(msg);
    }
}

// ════════════════════════════════════════════════════════════════════
//  RULE ENGINE
// ════════════════════════════════════════════════════════════════════

public class ReportRuleEngine : IRuleEngine
{
    private readonly IRuleLoader        _loader;
    private readonly IConditionRegistry _conditions;
    private readonly IActionRegistry    _actions;
    private readonly ILogger<ReportRuleEngine> _logger;

    public ReportRuleEngine(
        IRuleLoader        loader,
        IConditionRegistry conditions,
        IActionRegistry    actions,
        ILogger<ReportRuleEngine> logger)
    {
        _loader     = loader;
        _conditions = conditions;
        _actions    = actions;
        _logger     = logger;
    }

    public async Task<RuleEngineResult> ApplyRulesAsync(
        ReportRow row, RuleContext ctx, CancellationToken ct = default)
    {
        var ruleSet = await _loader.LoadRulesAsync(ct);
        var active  = ruleSet.Rules.Where(r => r.IsActive).OrderBy(r => r.Priority).ToList();
        var result  = new RuleEngineResult { TotalRulesEvaluated = active.Count };

        foreach (var rule in active)
        {
            bool fired = _conditions.Evaluate(rule.ConditionFn, row, ctx);
            _logger.LogDebug("Rule '{N}': '{Fn}' → {R}", rule.Name, rule.ConditionFn, fired);

            if (!fired) continue;

            _logger.LogInformation("Rule '{N}' fired on '{L}'.", rule.Name, row.LabelText);
            _actions.Execute(rule.ActionFn, row, rule.ActionParameters);

            row.Annotations.FiredRules.Add(rule.Name);
            result.FiredRuleNames.Add(rule.Name);
            result.RulesFired++;
        }

        return result;
    }
}
