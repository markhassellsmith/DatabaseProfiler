# Script Generation Modes Architecture

## Overview

**Script Generation Modes** lets users choose the output target for database DDL independently of the connected source provider. A user can render scripts for the current provider, ANSI SQL, or any supported provider target, enabling migration-oriented exports between supported database platforms.

> **Standards baseline:** The `ANSI SQL Standard` mode targets the common SQL-92 (ANSI SQL:1992) DDL subset. Platform-specific extensions such as `IDENTITY`, `SERIAL`, `AUTO_INCREMENT`, and `GENERATED AS IDENTITY` are excluded and belong in `Target Platform-Specific` mode.

**Status:** Partially implemented (settings + script export rendering override); remaining provider-level translation work is pending
**Timeline:** Initial implementation with SQLite (Phase 1); retrofit existing providers (Phase 2+)
**Scope:** All providers that support DDL generation (DiscoverObjectScriptAsync)

---

## Problem Statement

Currently:
- Each provider generates scripts in its native SQL dialect only
- SQL Server generates T-SQL
- PostgreSQL generates PostgreSQL dialect
- SQLite generates SQLite-specific DDL
- Users wanting to migrate between platforms must manually adapt scripts

**Goal:** Enable users to export DDL in either portable (ANSI) or optimized (platform-specific) format

---

## Architecture

### 1. ScriptGenerationMode Enum

**Location:** `DatabaseProfiler.App/Models/ScriptGenerationMode.cs`

```csharp
/// <summary>
/// Specifies the SQL dialect/syntax for generated DDL scripts.
/// </summary>
public enum ScriptGenerationMode
{
	/// <summary>
	/// ANSI SQL standard syntax (portable across platforms).
	/// Works on 80%+ of target databases with minimal adaptation.
	/// Includes comments documenting platform-specific adjustments.
	/// </summary>
	AnsiSqlStandard = 0,

	/// <summary>
	/// Target platform-specific syntax (optimized for immediate execution).
	/// Uses all native features and performance optimizations for the target platform.
	/// NOT portable; designed for direct execution on that specific DBMS.
	/// </summary>
	TargetPlatformSpecific = 1
}
```

### 2. Script Generation Request DTO

**Location:** `DatabaseProfiler.App/Models/ScriptGenerationRequest.cs`

```csharp
/// <summary>
/// Request to generate DDL script for a database object.
/// </summary>
public record ScriptGenerationRequest(
	DatabaseProviderType ProviderType,
	string DatabaseName,
	string SchemaName,
	string ObjectName,
	DatabaseObjectType ObjectType,
	ScriptGenerationMode Mode = ScriptGenerationMode.AnsiSqlStandard);
```

### 3. Updated IDatabaseMetadataProvider Interface

**Location:** `DatabaseProfiler.App/Services/Discovery/Providers/IDatabaseMetadataProvider.cs`

**Current Signature:**
```csharp
Task<string?> DiscoverObjectScriptAsync(
	string databaseName,
	string? schemaName,
	string objectName,
	DatabaseObjectType objectType);
```

**Enhanced Signature (Backward Compatible):**
```csharp
Task<string?> DiscoverObjectScriptAsync(
	string databaseName,
	string? schemaName,
	string objectName,
	DatabaseObjectType objectType,
	ScriptGenerationMode mode = ScriptGenerationMode.AnsiSqlStandard);
```

**Behavior:**
- Default parameter maintains backward compatibility
- Providers implement both modes in a single method
- SQL Server provider (existing): AnsiSqlStandard generates from stored procedures; TargetPlatformSpecific returns T-SQL (current behavior)
- SQLite provider (new): Both modes fully implemented
- Future: All providers retrofitted to support both modes

### 4. User Preference Storage

**Location:** `DatabaseProfiler.App/Models/UserPreference.cs` (new or existing settings class)

```csharp
public class DatabaseScriptPreferences
{
	/// <summary>
	/// Global default for Script Generation Mode.
	/// Can be overridden per connection/session.
	/// </summary>
	public ScriptGenerationMode DefaultScriptGenerationMode { get; set; } 
		= ScriptGenerationMode.AnsiSqlStandard;

	/// <summary>
	/// Whether to auto-refresh scripts when mode changes.
	/// </summary>
	public bool AutoRefreshScriptsOnModeChange { get; set; } = true;

	/// <summary>
	/// Per-provider overrides (if needed).
	/// </summary>
	public Dictionary<DatabaseProviderType, ScriptGenerationMode> ProviderDefaults { get; set; }
		= new();
}
```

**Storage Options:**
- Application Settings (appsettings.json)
- User Profile / Database
- Session State
- Browser LocalStorage (for web UI)

### 5. Script Browser UI Component

**Location:** Script Browser pages remain clean and focused; no mode selector dropdown shown per-screen

**Script Browser Display (Clean, Non-Intrusive):**
```
┌─────────────────────────────────────────────────────────┐
│ Script Browser - [Table Name]                           │
├─────────────────────────────────────────────────────────┤
│ [Copy] [Download] [Execute] [Help]                      │
├─────────────────────────────────────────────────────────┤
│ ┌─── DDL Script (ANSI SQL Standard) ────────────────┐ │
│ │ CREATE TABLE posts (                               │ │
│ │   id INT NOT NULL PRIMARY KEY,                     │ │
│ │   ...                                              │ │
│ │ );                                                 │ │
│ │                                                    │ │
│ │ CREATE INDEX idx_posts_author ...                 │ │
│ │ -- Note: See Platform Adaptation Guide for        │ │
│ │ -- target-specific syntax adjustments             │ │
│ └────────────────────────────────────────────────────┘ │
│                                                          │
│ [Platform Adaptation Guide] [Copy to Clipboard] [Close] │
└─────────────────────────────────────────────────────────┘
```

**Key Design:** The script mode is not visible/selectable here. It's purely set once in Settings.

### 5b. Settings UI Component

**Location:** `DatabaseProfiler.App/Pages/Settings/Index.cshtml` (or similar settings page)

**Settings Section: Database Script Generation**
```
┌─────────────────────────────────────────────────────────┐
│ ⚙️ DATABASE SCRIPT GENERATION                            │
├─────────────────────────────────────────────────────────┤
│                                                          │
│ ○ ANSI SQL Standard (default)                           │
│   Portable SQL works on 80%+ of platforms without       │
│   modification. Includes helpful adaptation comments.   │
│                                                          │
│ ○ Target Platform-Specific                              │
│   Optimized SQL for direct execution on specific        │
│   DBMS (SQL Server T-SQL, PostgreSQL, Oracle, etc.)     │
│                                                          │
│ ℹ️ This setting applies to all DDL script generation    │
│    across all database providers.                        │
│                                                          │
│ [Learn More: Platform Adaptation Guide] [Help]          │
│                                                          │
│ [Save] [Cancel]                                         │
└─────────────────────────────────────────────────────────┘
```

**Behavior:**
1. User sets preference once in Settings (not intrusive)
2. All Script Browser windows use this setting without displaying mode selector
3. Script header shows which mode is active: "DDL Script (ANSI SQL Standard)"
4. Preference persisted across sessions
5. User can change anytime in Settings without affecting current workflow

### 6. Implementation Strategy by Provider

#### SQLite (Phase 1 - New)
✅ **ANSI SQL Standard:**
- MapToStandardType() method (documented in SQLITE_IMPLEMENTATION_PLAN.md)
- Generated for immediate use
- Comments included for platform adaptations

✅ **Target Platform-Specific:**
- T-SQL for SQL Server: IDENTITY, dbo schema, brackets, nonclustered indexes
- PL/pgSQL for PostgreSQL: SERIAL, schema qualification, CASCADE options
- Oracle: NUMBER types, SEQUENCE, quota handling
- MySQL: AUTO_INCREMENT, ENGINE = InnoDB, backticks
- Db2: GENERATED ALWAYS AS IDENTITY, EXCLUSIVE tables
- Not applicable to SQLite itself

#### Existing Providers (SQL Server, PostgreSQL, Oracle, MySQL, Db2, Access) - Phase 2+

**SQL Server:**
- TargetPlatformSpecific (current): Use stored procedure sp_helptext or rebuild from stored definitions
- AnsiSqlStandard (new): Map T-SQL → ANSI SQL (remove IDENTITY → INT, convert sys. tables to INFORMATION_SCHEMA, etc.)

**PostgreSQL:**
- TargetPlatformSpecific (current): Use pg_get_ddl or pg_dump DDL
- AnsiSqlStandard (new): Map PostgreSQL → ANSI SQL (remove SERIAL → INT + SEQUENCE, convert oid types, etc.)

**Oracle:**
- TargetPlatformSpecific (current): Use DBMS_METADATA.GET_DDL
- AnsiSqlStandard (new): Map Oracle → ANSI SQL (NUMBER → INT/DECIMAL, remove constraints, schema qualification optional)

**MySQL:**
- TargetPlatformSpecific (current): Use SHOW CREATE TABLE, SHOW CREATE INDEX
- AnsiSqlStandard (new): Map MySQL → ANSI SQL (INT AUTO_INCREMENT → INT, ENGINE clauses removed)

**Db2:**
- TargetPlatformSpecific (current): Use SYSCAT tables and DB2 system functions
- AnsiSqlStandard (new): Map Db2 → ANSI SQL (GENERATED AS IDENTITY → INT, convert Db2-specific types)

**Access:**
- TargetPlatformSpecific (current): Use DAO/ODBC DDL generation
- AnsiSqlStandard (new): Map Access → ANSI SQL (remove Replication fields, long text types, etc.)

---

## User Workflows

### Workflow 1: Export ANSI SQL for Platform-Agnostic Documentation

**Scenario:** DBA wants to document schema in a format that works everywhere

1. Open Settings → Database Script Generation
2. Select: **ANSI SQL Standard**
3. Click Save
4. Open Script Browser for any table
5. Click "Download" → saves portable SQL file
6. User can run on any platform with minimal adaptation

**Result:** SQL that works on 80%+ of platforms without editing (applies to all scripts going forward)

### Workflow 2: Generate Platform-Specific SQL for Direct Execution

**Scenario:** DBA is migrating SQLite to SQL Server production

1. Open Settings → Database Script Generation
2. Select: **Target Platform-Specific**
3. Click Save
4. Connect to source SQLite database
5. Open Script Browser for target table
6. Click "Copy" or "Download"
7. Paste directly into SQL Server Management Studio
8. Run as-is; schema migrates with 100% fidelity

**Result:** Production-ready SQL optimized for target platform (applies to all scripts)

### Workflow 3: Cross-Platform Migration with Adaptation

**Scenario:** Migrating from SQL Server to PostgreSQL, need portable intermediate format

1. Open Settings → Database Script Generation
2. Select: **ANSI SQL Standard**
3. Click Save
4. Connect to source SQL Server database
5. Open Script Browser for target table
6. Click "Download" → saves portable SQL
7. Use Platform Adaptation Guide to adjust auto-increment syntax (IDENTITY → SERIAL)
8. Run on PostgreSQL; schema migrates with minimal edits

**Result:** 80%+ of SQL ready; user adapts platform-specific features using documented guide

---

## Implementation Roadmap

### Phase 1: Settings and SQLite Foundations
- [x] Design the `ScriptDialectOption` selection model
- [x] Document ANSI SQL approach and platform adaptations
- [x] Add "Script Generation" settings UI for a migration target (selected provider, ANSI SQL, and explicit provider targets)
- [x] Persist the user preference across sessions
- [x] Wire the setting into common table DDL: target-aware type mappings, quoting, identity syntax, and combined-script batch formatting
- [x] Record both the source provider and target dialect in exported manifests and combined scripts
- [x] Update Script Browser header to show the configured script target and disclose when displayed definitions remain source-provider SQL
- [x] Implement an explicit SQLite ANSI mode alongside SQLite-native mode
- [x] Test both modes with a SQLite test database

### Phase 2: Provider-Level Target Routing
- [x] Extend `IDatabaseMetadataProvider.DiscoverObjectScriptAsync()` so the selected target reaches provider script generation; non-SQLite providers retain the backward-compatible default implementation
- [x] SQL Server: target-aware table DDL plus explicit adaptation disclosure for preserved source definitions
- [x] PostgreSQL: target-aware table DDL plus explicit adaptation disclosure for preserved source definitions
- [x] Oracle: target-aware table DDL plus explicit adaptation disclosure for preserved source definitions
- [x] MySQL: target-aware table DDL plus explicit adaptation disclosure for preserved source definitions
- [x] Db2: target-aware table DDL plus explicit adaptation disclosure for preserved source definitions
- [x] Access: target-aware table DDL plus explicit adaptation disclosure for preserved source definitions
- [x] Propagate the selected target through Script Browser and Script Export object discovery
- [x] Preserve source object definitions with a prominent `TRANSLATION REQUIRED` warning when automatic conversion is unsafe
- [x] Add tests for selected-provider, cross-provider target, and ANSI warning behavior

### Phase 3: Deeper Translation and UX
- [x] Translate common view wrappers, identifier quoting, and selected common functions with explicit partial-translation notices
- [x] Frame Script Browser as a migration preview with safe-rendering and manual-review classifications
- [x] Expand view-query translation for recognized pagination forms, PostgreSQL/MySQL simple casts, and common temporal/null functions
- [x] Add provider-specific routine/function/procedure migration rules (preserve source syntax and classify required redesign work)
- [x] Add `MIGRATION-REVIEW.txt` reports for expressions and constructs that remain unsupported
- [x] Add "Platform Adaptation Guide" in Script Browser
- [x] Add tooltips in Settings explaining each target
- [x] Add "Copy target with migration comments" to Script Browser
- [x] Add per-export target selection, initialized from the Settings default
- [x] Add Migration Preview mode with source/target tabs and review classifications
- [x] Document that procedural-language conversion remains manual rather than claiming unsafe automatic translation

---

## Backward Compatibility

✅ **Backward Compatible Through the Provider Extension Point:**
- Existing calls to `DiscoverObjectScriptAsync()` continue to use the current-provider behavior.
- `IDatabaseMetadataProvider` supplies a default target-aware overload that delegates to each provider's existing native implementation.
- SQLite implements the target-aware overload for its explicit native and ANSI table-script modes.
- Non-SQLite providers preserve native object definitions until deeper Phase 3 semantic translation is implemented; cross-target exports explicitly disclose that limitation.

---

## Success Criteria

- [x] `ScriptDialectOption` selection model implemented
- [x] Architecture documented (this file)
- [x] Script Export and Settings integration points implemented
- [x] Script Generation settings section displays selected-provider, ANSI, and provider-specific options
- [x] User preference persisted across sessions
- [x] SQLite implementation explicitly supports both ANSI SQL Standard and SQLite-native modes
- [x] Script Browser header shows the configured target (non-intrusive, read-only) and discloses source-definition limitations
- [x] Mode change in Settings affects all subsequent Script Browser requests
- [x] Existing and new script-generation tests pass
- [x] SQLite-specific tests verify both ANSI and SQLite-native modes
- [x] Platform Adaptation Guide integrated into Script Browser
- [x] Provider retrofit plan documented
- [x] No disruption to the existing Script Browser workflow for unimplemented translation paths

---

## Resolved Decisions

1. **User preference storage**
   - **Decision:** Store the default target dialect with the existing encrypted, user-scoped settings file.
   - **Behavior implemented:** The default is global to the user/application scope, not duplicated per connection. Script Export provides a one-time per-export override initialized from that default.
   - **Rationale:** This keeps the common preference stable while allowing a migration target to change without modifying saved connections.

2. **Target platform selection**
   - **Decision:** Use a single target-dialect selection containing “Use currently selected provider,” ANSI SQL, and every supported provider.
   - **Behavior implemented:** The global selection is available in Settings, and Script Export provides the same complete list as an export-specific choice. No dependent two-control mode is used.

3. **Generation performance and caching**
   - **Decision:** Generate target scripts on demand.
   - **Behavior implemented:** No script cache is used because metadata freshness and selected object scope are more important than repeated-generation optimization at this stage. Existing export timeout and artifact-size protections remain authoritative.
   - **Deferred:** Add caching only if measured schema size or repeated exports show a material need.

4. **Documentation/export packaging**
   - **Decision:** Export a ZIP package containing one file per selected object, `COMBINED.sql`/`COMBINED.txt`, `MANIFEST.txt`, and `MIGRATION-REVIEW.txt`.
   - **Behavior implemented:** The package records source and target dialects, plus translation/review notices.

5. **Data type mapping completeness**
   - **Decision:** Translate the common cross-provider type set conservatively and preserve unknown or vendor-specific types for explicit review.
   - **Behavior implemented:** Common character, numeric, date/time, boolean, binary, and identifier types are mapped for supported targets. Migration review output identifies constructs requiring manual validation.
   - **Deferred:** Add tested mappings for UDTs, arrays, JSON/JSONB, spatial types, intervals, and other provider-specific types as concrete migration cases are encountered.

---

## Related Documentation

- [SQLITE_IMPLEMENTATION_PLAN.md](./SQLITE_IMPLEMENTATION_PLAN.md) - SQLite provider implementation
- [MULTI_DATABASE_STRATEGY.md](./MULTI_DATABASE_STRATEGY.md) - Multi-database provider strategy
- [Platform Adaptation Guide](./SQLITE_IMPLEMENTATION_PLAN.md#platform-adaptation-guide) - SQL adaptation for target platforms

