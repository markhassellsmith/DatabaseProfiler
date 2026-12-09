# Script Generation Modes Architecture

## Overview

**Script Generation Modes** is a system-wide feature that allows users to generate database DDL scripts in either **ANSI SQL Standard** or **Target Platform-Specific** format. This document outlines the architecture, implementation, and integration across all database providers.

> **Standards baseline:** The `ANSI SQL Standard` mode targets the common SQL-92 (ANSI SQL:1992) DDL subset. Platform-specific extensions such as `IDENTITY`, `SERIAL`, `AUTO_INCREMENT`, and `GENERATED AS IDENTITY` are excluded and belong in `Target Platform-Specific` mode.

**Status:** Proposed for SQLite launch; retrofittable to all existing providers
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

### Phase 1: SQLite Launch (This Sprint)
- [x] Design ScriptGenerationMode enum
- [x] Document ANSI SQL approach and platform adaptations (this PR)
- [ ] Implement SQLite DDL reconstruction for ANSI SQL Standard mode
- [ ] Add "Database Script Generation" setting to Settings UI (radio buttons: ANSI SQL Standard | Target Platform-Specific)
- [ ] Wire up setting to DDL generation (call DiscoverObjectScriptAsync with selected mode)
- [ ] Store user preference in settings (persisted across sessions)
- [ ] Update Script Browser header to show active mode: "DDL Script (ANSI SQL Standard)" or similar
- [ ] Test both modes with SQLite test database

### Phase 2: Retrofit Existing Providers (Next Sprint+)
- [ ] Update IDatabaseMetadataProvider.DiscoverObjectScriptAsync() signature (backward compatible)
- [ ] SQL Server: Implement ANSI SQL Standard mode
- [ ] PostgreSQL: Implement ANSI SQL Standard mode
- [ ] Oracle: Implement ANSI SQL Standard mode
- [ ] MySQL: Implement ANSI SQL Standard mode
- [ ] Db2: Implement ANSI SQL Standard mode
- [ ] Access: Implement ANSI SQL Standard mode (if applicable)
- [ ] Update all provider tests to verify both modes

### Phase 3: UX Enhancements (Future)
- [ ] Add "Platform Adaptation Guide" link in Script Browser help
- [ ] Add tooltips in Settings explaining each mode
- [ ] Add "Copy with Platform Comments" option to Script Browser
- [ ] Add "Export to Target Format" wizard (let user select target platform during export)
- [ ] Add "Migration Preview" mode (show before/after for target platform)

---

## Backward Compatibility

✅ **Fully Backward Compatible:**
- ScriptGenerationMode parameter has default value: `= ScriptGenerationMode.AnsiSqlStandard`
- Existing calls to `DiscoverObjectScriptAsync()` work unchanged
- Existing providers (SQL Server, etc.) continue generating their native dialect by default
- No breaking changes to existing tests or APIs

---

## Success Criteria

- [x] ScriptGenerationMode enum designed
- [x] Architecture documented (this file)
- [x] Integration points identified (IDatabaseMetadataProvider, Settings UI)
- [ ] SQLite implementation includes both ANSI SQL Standard and Target Platform-Specific modes
- [ ] Settings UI displays "Database Script Generation" section with mode radio buttons
- [ ] Script Browser header shows active mode (non-intrusive, read-only)
- [ ] User preference persisted across sessions
- [ ] Mode change in Settings affects all subsequent Script Browser windows
- [ ] All 153+ existing tests pass
- [ ] SQLite-specific tests verify both ANSI and SQLite-native modes
- [ ] Platform Adaptation Guide integrated into Script Browser help
- [ ] Future retrofit plan documented for existing providers
- [ ] No disruption to existing Script Browser workflow; setting is centralized in Settings UI

---

## Questions & Open Decisions

1. **Storage Location for User Preferences:**
   - Should this be stored in appsettings, database, or browser storage?
   - Should it be per-connection or global?
   - **Recommendation:** Global setting with per-connection override capability

2. **Target Platform Selection:**
   - When user selects "Target Platform-Specific", which platform do they target?
   - Should Script Browser show second dropdown to select target?
   - For SQLite: might be SQL Server, PostgreSQL, Oracle, MySQL, Db2
   - **Recommendation:** Add second dropdown "Target Platform" that enables/disables based on first mode selection

3. **Performance:**
   - Generating both modes for large schemas might be slow
   - Should we cache generated scripts?
   - **Recommendation:** Generate on-demand; cache for 5 minutes if unchanged

4. **Documentation Export:**
   - When exporting multiple tables, what format?
   - Single SQL file? Multiple files? ZIP archive?
   - **Recommendation:** ZIP archive with one SQL file per table + schema.sql master file

5. **Data Type Mapping Completeness:**
   - Current mapping covers common types; what about rare types?
   - UDTs, Array types, JSON types, etc.?
   - **Recommendation:** Start with common types; add edge cases incrementally

---

## Related Documentation

- [SQLITE_IMPLEMENTATION_PLAN.md](./SQLITE_IMPLEMENTATION_PLAN.md) - SQLite provider implementation
- [MULTI_DATABASE_STRATEGY.md](./MULTI_DATABASE_STRATEGY.md) - Multi-database provider strategy
- [Platform Adaptation Guide](./SQLITE_IMPLEMENTATION_PLAN.md#platform-adaptation-guide) - SQL adaptation for target platforms

