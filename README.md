# Report API

ASP.NET Core 8 Web API that reads `etl.TRCP1_DataDictionary`, applies a
JSON-configurable rule engine, and returns a **fully generic response** the UI
can render as a table without any hard-coded column or row knowledge.

---

## The Core Idea: DataKeyMappings

Every report's schema contains two things:

| Part | Purpose |
|---|---|
| `schema.columns` | Ordered list of columns: one **label** column + N **value** columns |
| `schema.dataKeyMappings` | Maps each `DataKey` → `labelText` (row label) + `valueColumn` (which column the value lands in) |

This means the schema fully describes how to build the table:

```
DataKey: DPG_VAR_Net_HK Trading_HK
  labelText   = "HK Trading (HK)"   → shown in the Hierarchy column
  valueColumn = "net"               → Value 362766.60 placed under the Net column

DataKey: DPG_VAR_VaR*_Net
  labelText   = "VaR"              → same label row as the root
  valueColumn = "varLimit"          → Value 15000000 placed under the VaR Limit column
```

Two DataKeys with the same `labelText` are **merged into one row** — each
contributing its value to a different column.

---

## Project Structure

```
ReportApi/
├── Controllers/
│   ├── ReportsController.cs        # Generic controller — all reports via /{reportId}
│   └── RulesController.cs          # Inspect & hot-reload rules.json
├── Extensions/
│   └── ServiceCollectionExtensions.cs
├── Middleware/
│   └── GlobalExceptionMiddleware.cs
├── Models/
│   └── Models.cs                   # ReportRequest, ReportResponse, ReportRow,
│                                   # ReportSchema, ColumnDescriptor, DataKeyMapping,
│                                   # RowMeta, RowAnnotations, rule engine models
├── Reports/
│   ├── IReportBuilder.cs           # Contract: BuildSchema, FetchRowsAsync, BuildSummary
│   └── VaR/
│       ├── VaRReportBuilder.cs     # Schema + DB fetch + DataKey pivoting
│       └── VaRRegistries.cs        # VaR condition & action functions
├── RuleEngine/
│   └── RuleEngine.cs               # IRuleEngine, BaseConditionRegistry,
│                                   # BaseActionRegistry, JsonRuleLoader
├── Services/
│   └── ReportService.cs            # Orchestrates builder + rule engine
├── rules.json                      # Business rules (hot-reloadable)
├── sample-response.json            # Example API response
└── Program.cs
```

---

## Quick Start

```bash
# 1. Set your connection string in appsettings.json
# 2. Run
dotnet restore && dotnet run
# Swagger → https://localhost:5001/swagger
```

---

## Endpoints

| Method | Route | Description |
|--------|-------|-------------|
| `GET`  | `/api/v1/reports` | List all registered report IDs |
| `GET`  | `/api/v1/reports/{reportId}?reportDate=2025-12-05&revalType=EOD` | Generate report |
| `POST` | `/api/v1/reports/{reportId}` | Same via JSON body |
| `GET`  | `/api/v1/rules` | Inspect loaded rules |
| `POST` | `/api/v1/rules/reload` | Hot-reload rules.json without restart |
| `GET`  | `/health` | Health check |

---

## Response Structure

```json
{
  "reportId": "var",
  "schema": {
    "columns": [
      { "key": "hierarchy", "header": "Hierarchy", "columnRole": "label", "styleHint": "indent-by-depth" },
      { "key": "net",       "header": "Net",        "columnRole": "value", "format": "decimal:10" },
      { "key": "varLimit",  "header": "VaR Limit",  "columnRole": "value", "format": "decimal:2"  }
    ],
    "dataKeyMappings": [
      { "dataKey": "DPG_VAR_Net_HK Trading_HK",  "labelText": "HK Trading (HK)", "valueColumn": "net",      "rowOrder": 2, "depth": 2 },
      { "dataKey": "DPG_VAR_VaR*_HK Trading_HK", "labelText": "HK Trading (HK)", "valueColumn": "varLimit", "rowOrder": 2, "depth": 2 }
    ]
  },
  "rows": [
    {
      "labelText": "HK Trading (HK)",
      "values":    { "net": 362766.6049, "varLimit": null },
      "meta":      { "depth": 2, "isSummary": false, "rowOrder": 2 },
      "annotations": {
        "severity": null,
        "ruleMessages": ["No VaR limit configured for this node"],
        "firedRules": ["NoVaRLimitRule"],
        "flags": {}
      }
    }
  ],
  "summary": { "totalNet": 10525790.88, "limitBreachCount": 0 }
}
```

### How the UI renders the table

```
// 1. Read schema.columns for headers (in order ascending)
// 2. For each row:
//    - First column (role="label"): render row.labelText, indent by row.meta.depth
//    - Other columns (role="value"): render row.values[column.key] ?? column.nullText
//    - Row style: driven by row.annotations.severity
//    - Tooltip: row.annotations.ruleMessages
```

---

## Rule Engine

Rules in `rules.json` reference named C# functions.

```json
{
  "name": "LimitBreachRule",
  "conditionFn": "IsLimitBreached",
  "actionFn":    "SetLimitBreached",
  "actionParameters": { "severity": "HIGH", "message": "VaR limit breached" }
}
```

### Condition functions (VaR)

| Name | True when |
|---|---|
| `IsLimitBreached` | `net > varLimit` (both non-null) |
| `IsNetNegative` | `net < 0` |
| `IsNetAbove5M` | `net > 5,000,000` |
| `IsNetAbove1M` | `net > 1,000,000` |
| `IsLeafWithNoLimit` | non-summary row with no varLimit |
| `IsMaxNetInReport` | `net` equals the report-wide maximum (cross-row) |

### Action functions

| Name | Effect |
|---|---|
| `SetLimitBreached` | `flags.IsLimitBreached = true`, escalates severity |
| `SetNegativeNet` | `flags.HasNegativeNet = true`, escalates severity |
| `EscalateSeverity` | Raises severity (never downgrades) |
| `SetFlag` | Sets a named boolean in `annotations.flags` |
| `AddInfo` | Appends a message only |

Reload rules without restarting: `POST /api/v1/rules/reload`

---

## Adding a New Report

**1. Create** `Reports/PnL/PnLReportBuilder.cs`:

```csharp
public class PnLReportBuilder : IReportBuilder
{
    public string ReportId    => "pnl";
    public string ReportTitle => "P&L Report";
    public IReadOnlyList<string> AllowedRevalTypes => ["EOD", "INTRADAY"];

    public ReportSchema BuildSchema() => new()
    {
        Columns = [
            new() { Key = "desk",     Header = "Desk",      ColumnRole = "label", Order = 1 },
            new() { Key = "dailyPnl", Header = "Daily P&L", ColumnRole = "value", Order = 2, Format = "decimal:2" },
            new() { Key = "mtdPnl",   Header = "MTD P&L",   ColumnRole = "value", Order = 3, Format = "decimal:2" },
        ],
        DataKeyMappings = [
            new() { DataKey = "DPG_PNL_Daily_Rates", LabelText = "Rates Desk", ValueColumn = "dailyPnl", RowOrder = 0 },
            new() { DataKey = "DPG_PNL_MTD_Rates",   LabelText = "Rates Desk", ValueColumn = "mtdPnl",   RowOrder = 0 },
            // ... more mappings
        ]
    };
    // implement FetchRowsAsync + BuildSummary
}
```

**2. Register** in `ServiceCollectionExtensions.cs`:
```csharp
services.AddScoped<IReportBuilder, PnLReportBuilder>();
```

Route `/api/v1/reports/pnl` is immediately live — zero other changes.

---

## Source Table

```sql
etl.TRCP1_DataDictionary
  SystemDate  DATE          -- reportDate parameter
  RevalType   NVARCHAR      -- revalType parameter (e.g. "EOD")
  DataKey     NVARCHAR      -- e.g. "DPG_VAR_Net_HK Trading_HK"
  Value       DECIMAL       -- numeric value mapped via DataKeyMappings
  ValueTxt    NVARCHAR      -- short label (e.g. "HK")
  RunTime     DATETIME
```
