# Report API

ASP.NET Core 8 Web API that reads from `etl.TRCP1_DataDictionary`, applies a JSON-configurable rule engine, and returns a **fully generic response** that any UI can consume without hard-coding column names.

---

## Project Structure

```
ReportApi/
├── Controllers/
│   ├── ReportsController.cs        # Single generic controller — all report types
│   └── RulesController.cs          # Rule inspection & hot-reload
├── Extensions/
│   └── ServiceCollectionExtensions.cs
├── Middleware/
│   └── GlobalExceptionMiddleware.cs
├── Models/
│   └── Models.cs                   # ReportRequest, ReportResponse, ReportRow,
│                                   # ColumnDescriptor, RuleEngine models
├── Reports/
│   ├── IReportBuilder.cs           # Contract every report must implement
│   └── VaR/
│       ├── VaRReportBuilder.cs     # Fetches + pivots TRCP1_DataDictionary rows
│       └── VaRRegistries.cs        # VaR condition & action functions
├── RuleEngine/
│   └── RuleEngine.cs               # IRuleEngine, BaseConditionRegistry,
│                                   # BaseActionRegistry, JsonRuleLoader
├── Services/
│   └── ReportService.cs            # Orchestrates builder + rule engine
├── rules.json                      # Business rules (hot-reloadable)
├── appsettings.json
└── Program.cs
```

---

## Quick Start

### 1. Configure the connection string

Edit `appsettings.json`:
```json
"ConnectionStrings": {
  "DefaultConnection": "Server=YOUR_SERVER;Database=YOUR_DB;Trusted_Connection=True;TrustServerCertificate=True;"
}
```

### 2. Run

```bash
dotnet restore
dotnet run
```

Swagger UI → `https://localhost:5001/swagger`

---

## Endpoints

| Method | Route | Description |
|--------|-------|-------------|
| `GET`  | `/api/v1/reports` | List all registered report IDs |
| `GET`  | `/api/v1/reports/{reportId}?reportDate=2025-12-05&revalType=EOD` | Generate a report |
| `POST` | `/api/v1/reports/{reportId}` | Same — parameters in JSON body |
| `GET`  | `/api/v1/rules` | Inspect loaded rules |
| `POST` | `/api/v1/rules/reload` | Hot-reload rules.json (no restart needed) |
| `GET`  | `/health` | Health check |

### Available reportIds

| reportId | Description |
|----------|-------------|
| `var` | VaR Hierarchy Report — reads `etl.TRCP1_DataDictionary` |

---

## Generic Response Shape

Every report returns the **same envelope** regardless of report type.  
The UI reads `schema` to know what columns exist — no hard-coding.

```json
{
  "success": true,
  "reportId": "var",
  "reportTitle": "VaR Hierarchy Report",
  "reportDate": "2025-12-05T00:00:00",
  "revalType": "EOD",

  "schema": [
    { "key": "hierarchy", "header": "Hierarchy", "dataType": "string",  "order": 1, "nullText": "–",    "styleHint": "indent-depth" },
    { "key": "net",       "header": "Net",        "dataType": "number",  "order": 2, "nullText": "None", "format": "decimal:10" },
    { "key": "varLimit",  "header": "VaR Limit",  "dataType": "number",  "order": 3, "nullText": "None", "format": "decimal:2"  }
  ],

  "rows": [
    {
      "columns": {
        "hierarchy": "HK Trading (HK)",
        "net": 362766.6049,
        "varLimit": null,
        "depth": 2,
        "isSummary": false
      },
      "annotations": {
        "severity": null,
        "ruleMessages": ["No VaR limit configured for this node"],
        "firedRules": ["NoVaRLimitRule"],
        "flags": {}
      }
    }
  ],

  "summary": {
    "totalNet": 9524998.71,
    "limitBreachCount": 1,
    "highSeverityCount": 2,
    "mediumSeverityCount": 3
  },

  "totalRows": 6,
  "rulesApplied": 10,
  "generatedAt": "2026-03-12T14:16:50Z"
}
```

### ColumnDescriptor fields

| Field | Purpose |
|-------|---------|
| `key` | Matches the key in `row.columns` |
| `header` | Table column header text |
| `dataType` | `"string"` \| `"number"` \| `"boolean"` \| `"date"` |
| `format` | `"decimal:2"`, `"currency:USD"`, `"percent"`, `"date:yyyy-MM-dd"` |
| `nullText` | What the UI displays when value is `null` |
| `order` | Column render order |
| `sortable` | Whether column is sortable |
| `styleHint` | UI styling hint e.g. `"indent-depth"`, `"badge-severity"` |

---

## Rule Engine

Rules are stored in **`rules.json`** — no recompile needed to add or change rules.  
Reload at runtime: `POST /api/v1/rules/reload`

### Rule schema

```json
{
  "name":        "LimitBreachRule",
  "description": "Net > VaRLimit",
  "isActive":    true,
  "priority":    1,
  "conditionFn": "IsLimitBreached",
  "actionFn":    "SetLimitBreached",
  "actionParameters": {
    "severity": "HIGH",
    "message":  "VaR limit breached: Net exceeds VaRLimit"
  }
}
```

### VaR condition functions

| conditionFn | Returns true when |
|---|---|
| `IsLimitBreached` | Net > VaRLimit (both non-null) |
| `IsNetNegative` | Net < 0 |
| `IsNetAbove5M` | Net > 5,000,000 |
| `IsNetAbove1M` | Net > 1,000,000 |
| `IsLeafWithNoLimit` | Non-summary row with no VaRLimit |
| `IsMaxNetInReport` | Net equals the report-wide maximum (uses RuleContext) |

### Universal action functions (all reports)

| actionFn | What it does |
|---|---|
| `EscalateSeverity` | Raises severity (HIGH > MEDIUM > LOW — never downgrades) |
| `SetFlag` | Sets a named boolean in `annotations.flags` |
| `AddInfo` | Appends a message only |
| `SetColumnValue` | Overwrites a column value |

### VaR-specific action functions

| actionFn | What it does |
|---|---|
| `SetLimitBreached` | Sets `flags.IsLimitBreached = true`, escalates severity |
| `SetNegativeNet` | Sets `flags.HasNegativeNet = true`, escalates severity |

---

## Adding a New Report

Create one file implementing `IReportBuilder`:

```csharp
// Reports/PnL/PnLReportBuilder.cs
public class PnLReportBuilder : IReportBuilder
{
    public string ReportId    => "pnl";
    public string ReportTitle => "P&L Report";
    public IReadOnlyList<string> AllowedRevalTypes => ["EOD", "INTRADAY"];

    public IReadOnlyList<ColumnDescriptor> BuildSchema() => [ /* define your columns */ ];
    public Task<IReadOnlyList<ReportRow>>  FetchRowsAsync(ReportRequest r, CancellationToken ct) { /* query DB */ }
    public Dictionary<string, object?>    BuildSummary(IReadOnlyList<ReportRow> rows) { /* totals */ }
}
```

Register in `ServiceCollectionExtensions.cs`:
```csharp
services.AddScoped<IReportBuilder, PnLReportBuilder>();
```

Route `/api/v1/reports/pnl` is live immediately — **no new controller, no new service**.

---

## Source Table

```
etl.TRCP1_DataDictionary
  SystemDate  DATE          → reportDate parameter
  Site        NVARCHAR
  RevalType   NVARCHAR      → revalType parameter  (e.g. "EOD")
  DataKey     NVARCHAR      → encodes metric + hierarchy token
  Value       DECIMAL       → numeric value
  ValueTxt    NVARCHAR      → short label
  RunTime     DATETIME
```

**DataKey mapping for VaR:**

| DataKey pattern | Column |
|---|---|
| `DPG_VAR_Net_<token>` | `net` |
| `DPG_VAR_VaR*_<token>` | `varLimit` |

---

## Tech Stack

| Concern | Library |
|---------|---------|
| Framework | ASP.NET Core 8 |
| ORM | Dapper |
| DB | SQL Server (`Microsoft.Data.SqlClient`) |
| Logging | Serilog (Console + rolling file) |
| API docs | Swashbuckle / Swagger |
| Caching | `IMemoryCache` |
