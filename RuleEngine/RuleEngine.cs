using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using ReportApi.Models;

namespace ReportApi.RuleEngine;

// ════════════════════════════════════════════════════════════════════
//  CORE INTERFACES
// ════════════════════════════════════════════════════════════════════

/// <summary>
/// Applies all active rules from the JSON configuration to a single ReportRow.
/// </summary>
public interface IRuleEngine
{
    Task<RuleEngineResult> ApplyRulesAsync(
        ReportRow   row,
        RuleContext  context,
        CancellationToken ct = default);
}

/// <summary>Loads rule definitions from a JSON file, with optional caching.</summary>
public interface IRuleLoader
{
    Task<RuleSet> LoadRulesAsync(CancellationToken ct = default);
}

/// <summary>
/// Registry of named condition functions.
/// Each entry: string name → (ReportRow, RuleContext) → bool
/// </summary>
public interface IConditionRegistry
{
    bool Evaluate(string conditionFn, ReportRow row, RuleContext context);

    /// <summary>Returns all registered condition names (for discovery / documentation).</summary>
    IReadOnlyList<string> RegisteredConditions { get; }
}

/// <summary>
/// Registry of named action functions.
/// Each entry: string name → (ReportRow, Dictionary&lt;string,string&gt;) → void
/// </summary>
public interface IActionRegistry
{
    void Execute(string actionFn, ReportRow row, Dictionary<string, string> parameters);

    /// <summary>Returns all registered action names (for discovery / documentation).</summary>
    IReadOnlyList<string> RegisteredActions { get; }
}

// ════════════════════════════════════════════════════════════════════
//  RULE LOADER
// ════════════════════════════════════════════════════════════════════

public class JsonRuleLoader : IRuleLoader
{
    private const string CacheKey = "RuleEngine_Rules";

    private readonly string _rulesFilePath;
    private readonly bool   _enableCaching;
    private readonly int    _cacheDurationMinutes;
    private readonly IMemoryCache          _cache;
    private readonly ILogger<JsonRuleLoader> _logger;

    public JsonRuleLoader(
        IConfiguration config,
        IMemoryCache cache,
        ILogger<JsonRuleLoader> logger)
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
            throw new FileNotFoundException($"Rules file not found at path: {_rulesFilePath}");

        var json = await File.ReadAllTextAsync(_rulesFilePath, ct);
        var ruleSet = JsonSerializer.Deserialize<RuleSet>(json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Failed to deserialise rules.json.");

        if (_enableCaching)
        {
            _cache.Set(CacheKey, ruleSet, TimeSpan.FromMinutes(_cacheDurationMinutes));
            _logger.LogInformation("Rules cached for {M} minutes.", _cacheDurationMinutes);
        }

        _logger.LogInformation(
            "Loaded {N} rules from '{Path}'.", ruleSet.Rules.Count, _rulesFilePath);

        return ruleSet;
    }
}

// ════════════════════════════════════════════════════════════════════
//  BASE CONDITION REGISTRY
//  Provides universal conditions that work on any ReportRow because
//  they operate on the generic Columns bag and Annotations.
//  Per-report registries inherit this and add domain-specific conditions.
// ════════════════════════════════════════════════════════════════════

public abstract class BaseConditionRegistry : IConditionRegistry
{
    private readonly Dictionary<string, Func<ReportRow, RuleContext, bool>> _conditions;
    private readonly ILogger _logger;

    protected BaseConditionRegistry(ILogger logger)
    {
        _logger = logger;

        // ── Universal conditions available to every report ────────────
        _conditions = new(StringComparer.OrdinalIgnoreCase)
        {
            // Column-value numeric comparisons
            ["ColumnIsNull"] = (row, _) =>
                GetNumericParam(row, "column") is null,

            ["ColumnIsNegative"] = (row, _) =>
                GetColumnDecimal(row, "column") < 0m,

            ["ColumnIsPositive"] = (row, _) =>
                GetColumnDecimal(row, "column") > 0m,

            ["ColumnAboveThreshold"] = (row, _) =>
            {
                var val       = GetColumnDecimal(row, "column");
                var threshold = GetColumnDecimal(row, "threshold");
                return val > threshold;
            },

            // Severity checks
            ["SeverityIsHigh"]   = (row, _) => row.Annotations.Severity == "HIGH",
            ["SeverityIsMedium"] = (row, _) => row.Annotations.Severity == "MEDIUM",
            ["HasAnySeverity"]   = (row, _) => row.Annotations.Severity is not null,

            // Flag checks
            ["FlagIsTrue"] = (row, _) =>
                row.Annotations.Flags.TryGetValue("flag", out var f) && f is true,
        };

        // Merge in the domain-specific conditions from the subclass
        foreach (var (key, fn) in DomainConditions)
            _conditions[key] = fn;
    }

    /// <summary>
    /// Override in each report-specific registry to add domain conditions.
    /// These are merged with the universal conditions above.
    /// </summary>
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
            _logger.LogError(ex, "Error evaluating condition '{Fn}'.", conditionFn);
            return false;
        }
    }

    // ── Column accessor helpers (available to all subclasses) ─────────

    protected static decimal GetColumnDecimal(ReportRow row, string key)
    {
        if (!row.Columns.TryGetValue(key, out var raw) || raw is null) return 0m;
        return raw is decimal d ? d : Convert.ToDecimal(raw);
    }

    protected static object? GetNumericParam(ReportRow row, string key) =>
        row.Columns.TryGetValue(key, out var v) ? v : null;
}

// ════════════════════════════════════════════════════════════════════
//  BASE ACTION REGISTRY
//  Universal actions that work on any ReportRow via the Columns bag.
//  Per-report registries inherit this and add domain-specific actions.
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

        // ── Universal actions available to every report ───────────────
        _actions = new(StringComparer.OrdinalIgnoreCase)
        {
            // Escalate severity — never downgrades
            ["EscalateSeverity"] = (row, p) =>
            {
                SetSeverity(row, p);
                AddMessage(row, p);
            },

            // Set a named boolean flag in Annotations.Flags
            ["SetFlag"] = (row, p) =>
            {
                if (p.TryGetValue("flagKey", out var key))
                    row.Annotations.Flags[key] = true;
                AddMessage(row, p);
            },

            // Clear a named flag
            ["ClearFlag"] = (row, p) =>
            {
                if (p.TryGetValue("flagKey", out var key))
                    row.Annotations.Flags.Remove(key);
            },

            // Append an informational message only
            ["AddInfo"] = (row, p) => AddMessage(row, p),

            // Overwrite a column value (useful for computed/derived columns)
            ["SetColumnValue"] = (row, p) =>
            {
                if (p.TryGetValue("columnKey", out var colKey) &&
                    p.TryGetValue("columnValue", out var colVal))
                {
                    row.Columns[colKey] = colVal;
                }
                AddMessage(row, p);
            },
        };

        // Merge in the domain-specific actions from the subclass
        foreach (var (key, fn) in DomainActions)
            _actions[key] = fn;
    }

    /// <summary>
    /// Override in each report-specific registry to add domain actions.
    /// These are merged with the universal actions above.
    /// </summary>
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
            _logger.LogError(ex, "Error executing action '{Fn}'.", actionFn);
        }
    }

    // ── Shared helpers (available to all subclasses) ──────────────────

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
//  GENERIC RULE ENGINE  (orchestrates loader + registries)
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

        var active = ruleSet.Rules
            .Where(r => r.IsActive)
            .OrderBy(r => r.Priority)
            .ToList();

        var result = new RuleEngineResult { TotalRulesEvaluated = active.Count };

        foreach (var rule in active)
        {
            bool fired = _conditions.Evaluate(rule.ConditionFn, row, ctx);

            _logger.LogDebug("Rule '{Name}': '{Fn}' → {R}", rule.Name, rule.ConditionFn, fired);

            if (!fired) continue;

            _logger.LogInformation(
                "Rule '{Name}' fired → action '{ActionFn}'.", rule.Name, rule.ActionFn);

            _actions.Execute(rule.ActionFn, row, rule.ActionParameters);

            row.Annotations.FiredRules.Add(rule.Name);
            result.FiredRuleNames.Add(rule.Name);
            result.RulesFired++;
        }

        return result;
    }
}
