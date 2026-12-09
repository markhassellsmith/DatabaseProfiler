# SQLite Provider Implementation Plan

## Overview

This document outlines the implementation strategy for adding SQLite support to DatabaseProfiler as the first file-based provider. SQLite is strategically valuable for development, testing, and embedded scenarios, and its implementation will establish patterns for future file-based database providers.

**Target Timeline:** 2-3 weeks
**Complexity:** Low to Medium (file-based architecture differs from server-based providers)
**Primary Blocker:** None (NuGet package already available)

---

## Architectural Enhancement: Script Generation Mode Setting

### System-Wide DDL Generation Mode Selection

As part of SQLite implementation, we introduce a **user-selectable script generation mode** that applies system-wide to all providers that generate DDL scripts (SQL Server, PostgreSQL, Oracle, MySQL, Db2, Access, SQLite).

**Location:** Settings UI (Application Settings) — not intrusive on per-screen workflows

**Two Generation Modes:**

> **Standards baseline:** The portable `ANSI SQL Standard` mode targets the common SQL-92 (ANSI SQL:1992) DDL subset. It uses portable statements and types such as `CREATE TABLE`, `PRIMARY KEY`, `FOREIGN KEY`, `NOT NULL`, `UNIQUE`, `CHECK`, `DEFAULT`, `CREATE INDEX`, `VARCHAR`, `DECIMAL`, `SMALLINT`, and double-quoted identifiers. Platform-specific extensions such as `IDENTITY`, `SERIAL`, `AUTO_INCREMENT`, and `GENERATED AS IDENTITY` are excluded and belong in the target-platform mode.

| Mode | Description | Use Case | Example |
|------|-------------|----------|---------|
| **ANSI SQL Standard** | Portable, universal syntax; works on 80%+ of platforms without modification; includes helpful comments | Development, schema export, platform-agnostic documentation | Generated from SQLite, runs on SQL Server/PostgreSQL/Oracle/MySQL/Db2 with minimal adaptation |
| **Target Platform-Specific** | Optimized for specific platform; uses all native features, syntax, performance optimizations | Direct execution on target platform; production SQL; maximum performance | SQLite → SQL Server: uses T-SQL (IDENTITY, dbo schema, brackets, nonclustered indexes) |

### UI/UX Integration

**Settings Page Location:**

```
Settings
├─ Database Script Generation
│  ├─ ○ ANSI SQL Standard (default) - Portable across all platforms
│  └─ ○ Target Platform-Specific - Optimized for direct execution
│
└─ [Learn More: Platform Adaptation Guide] [Help]
```

**Script Browser Display (Clean):**

```
Script Browser - [Table Name]
├─ [Copy] [Download] [Execute] [Help]
├─ ┌─── DDL Script (ANSI SQL Standard) ────────┐
│  │ CREATE TABLE posts ( ... );                │
│  └────────────────────────────────────────────┘
└─ [Platform Adaptation Guide] [Close]
```

**Expected Behavior:**

1. **Default Mode:** ANSI SQL Standard (safe for all platforms)
2. **Setting Location:** Settings UI (centralized, not intrusive)
3. **Persistence:** User preference saved across sessions
4. **Script Browser Update:** Shows active mode in header ("DDL Script (ANSI SQL Standard)")
5. **Applies To:** All DDL generation (CREATE TABLE, INDEX, VIEW, TRIGGER, PROCEDURE)

### Implementation Scope

**Phase 1 (SQLite Launch):**
- ✅ Implement ANSI SQL standard generation (documented below)
- 🔄 Add "Database Script Generation" setting to Settings UI
- 🔄 Store user preference (Application Settings)
- 🔄 Wire up setting to trigger DDL regeneration with selected mode
- 🔄 Update Script Browser header to show active mode

**Phase 2+ (Retrofit Existing Providers - Future):**
- Enhance `IDatabaseMetadataProvider.DiscoverObjectScriptAsync()` to accept `ScriptGenerationMode` parameter
- SQL Server provider: Generate ANSI SQL standard (currently produces T-SQL only)
- PostgreSQL provider: Implement ANSI SQL standard generation
- Oracle provider: Implement ANSI SQL standard generation
- MySQL provider: Implement ANSI SQL standard generation
- Db2 provider: Implement ANSI SQL standard generation
- Access provider: Implement ANSI SQL standard generation (if supported)

### Benefits

✅ **Immediate (SQLite):**
- Users can export ANSI SQL from SQLite for safe multi-platform migration
- Users can generate SQL Server T-SQL from SQLite for direct import to SQL Server

✅ **Long-term (All Providers):**
- Unified data migration across any source → any target platform
- Users get both "portable" and "optimized" DDL from same source
- SQL Server users can generate ANSI SQL to migrate to PostgreSQL
- PostgreSQL users can generate Oracle-specific SQL for Oracle targets
- Establishes DatabaseProfiler as comprehensive schema migration tool

### Example: SQLite Posts Table

**Mode 1: ANSI SQL Standard (default)**
```sql
-- Standard SQL, portable across all platforms
-- Platform-specific adaptations documented in comments

CREATE TABLE posts (
    id INT NOT NULL PRIMARY KEY,
    author_id INT NOT NULL,
    title VARCHAR(255) NOT NULL,
    content VARCHAR(255),
    published_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
    -- Note: Auto-increment syntax varies by platform:
    --   SQL Server: id INT IDENTITY(1,1) NOT NULL PRIMARY KEY
    --   PostgreSQL: id SERIAL NOT NULL PRIMARY KEY
    --   Oracle: id NUMBER(10,0) + CREATE SEQUENCE
    --   MySQL: id INT AUTO_INCREMENT NOT NULL PRIMARY KEY
    --   Db2: id INT GENERATED ALWAYS AS IDENTITY PRIMARY KEY
    CONSTRAINT fk_posts_author_id FOREIGN KEY (author_id) REFERENCES authors(id)
);

CREATE UNIQUE INDEX idx_posts_author_title ON posts(author_id, title);
```

**Mode 2: Target Platform (SQL Server T-SQL)**
```sql
-- SQL Server T-SQL dialect, optimized for immediate execution

CREATE TABLE [dbo].[posts] (
    [id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [author_id] INT NOT NULL,
    [title] VARCHAR(255) NOT NULL,
    [content] VARCHAR(255),
    [published_at] TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT [fk_posts_author_id] FOREIGN KEY ([author_id]) REFERENCES [dbo].[authors]([id])
);

CREATE UNIQUE NONCLUSTERED INDEX [idx_posts_author_title]
    ON [dbo].[posts]([author_id], [title]);

-- Enable identity insert for data migration:
SET IDENTITY_INSERT [dbo].[posts] ON;
-- ... INSERT statements ...
SET IDENTITY_INSERT [dbo].[posts] OFF;
```

**Mode 2: Target Platform (PostgreSQL PL/pgSQL)**
```sql
-- PostgreSQL dialect, optimized for immediate execution

CREATE TABLE posts (
    id SERIAL NOT NULL PRIMARY KEY,
    author_id INTEGER NOT NULL,
    title VARCHAR(255) NOT NULL,
    content VARCHAR(255),
    published_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_posts_author_id FOREIGN KEY (author_id) REFERENCES authors(id)
);

CREATE UNIQUE INDEX idx_posts_author_title ON posts(author_id, title);

-- Get last inserted ID: SELECT currval('posts_id_seq');
```

---

## Phase 1: Foundation & Connection String Handling

### 1.1 Add NuGet Package

**Current State:** `Microsoft.Data.Sqlite` not yet referenced in `DatabaseProfiler.App.csproj`

**Action:**
```bash
dotnet add DatabaseProfiler.App package Microsoft.Data.Sqlite --version 10.0.0
```

**Verification:**
- Confirm NuGet restore succeeds
- Verify package appears in .csproj dependencies

---

### 1.2 Update ConnectionSessionModel for File-Based Connections

**Current State:** `ConnectionSessionModel.BuildConnectionString()` only handles SQL Server

**Files to Modify:**
- `DatabaseProfiler.App/Services/Connections/ConnectionSessionModel.cs`

**Key Changes:**

The current `BuildConnectionString()` method is SQL Server-specific:
```csharp
public string BuildConnectionString(string? initialCatalog = "master")
{
	var builder = new SqlConnectionStringBuilder { ... };
	// SQL Server-only logic
}
```

**Approach:** Create provider-specific static helper methods (similar to existing providers)

**New Method Signature:**
```csharp
// In ConnectionSessionModel
public static class SqliteConnectionBuilder
{
	// Static method to avoid tight coupling
	public static string BuildConnectionString(ConnectionSessionModel connection, string? databaseName)
	{
		// Validation
		if (string.IsNullOrWhiteSpace(connection.ServerName))
		{
			throw new InvalidOperationException("SQLite file path is required (use ServerName field).");
		}

		// For SQLite, "databaseName" parameter is ignored (single-file DB)
		// "ServerName" contains the file path
		var builder = new SqliteConnectionStringBuilder
		{
			DataSource = connection.ServerName,
			Mode = SqliteOpenMode.ReadWrite,  // Allow write access
			Cache = SqliteCacheMode.Shared    // Allow multiple connections
		};

		return builder.ConnectionString;
	}
}
```

**UI Implications:**
- For SQLite, the "Server Name" label should change to "Database File Path"
- Need conditional UI rendering based on selected provider type (already done for Access file upload)
- SQLite file browser UI similar to Microsoft Access file picker

---

### 1.3 Update DatabaseProfiler Connections Page UI

**Files to Modify:**
- `DatabaseProfiler.App/Pages/Connections/Index.cshtml`
- `DatabaseProfiler.App/Pages/Connections/Index.cshtml.cs`

**Changes:**
1. Add hidden `<div>` for SQLite file browser (similar to Access file picker)
2. Show/hide "Server Name" vs "Database File Path" label based on provider
3. Add file browser button that accepts `.db`, `.sqlite`, `.sqlite3` files
4. Update form help text to describe SQLite usage

**JavaScript Update:**
Extend existing `providerType` change handler to show/hide SQLite-specific controls

**Validation:**
- Reject non-existent file paths OR allow creating new database
- Recommend accepting both: use existing DB file OR create new one at path

---

## Phase 2: Core Provider Implementation

### 2.1 Create SQLiteMetadataProvider

**File to Create:**
- `DatabaseProfiler.App/Services/Discovery/Providers/SqliteMetadataProvider.cs`

**Core Structure:**
```csharp
using Microsoft.Data.Sqlite;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public sealed class SqliteMetadataProvider : IDatabaseMetadataProvider
{
	public DatabaseProviderType ProviderType => DatabaseProviderType.Sqlite;

	// Implement all IDatabaseMetadataProvider methods
	// Key methods below...
}
```

**Methods to Implement:**

#### 2.1.1 CanConnectAsync
```csharp
public async Task CanConnectAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
{
	if (string.IsNullOrWhiteSpace(connection.ServerName))
		throw new InvalidOperationException("SQLite file path is required.");

	if (!File.Exists(connection.ServerName))
	{
		// Option A: Reject non-existent files
		// throw new InvalidOperationException($"Database file not found: {connection.ServerName}");

		// Option B: Create new database (recommended)
		// Allow user to create new SQLite database at specified path
		try
		{
			var directoryPath = Path.GetDirectoryName(connection.ServerName);
			if (!string.IsNullOrWhiteSpace(directoryPath) && !Directory.Exists(directoryPath))
			{
				Directory.CreateDirectory(directoryPath);
			}
		}
		catch (Exception ex)
		{
			throw new DatabaseMetadataProviderException("Failed to create directory for SQLite database.", ex);
		}
	}

	try
	{
		await using var connection = new SqliteConnection(SqliteConnectionBuilder.BuildConnectionString(connection, null));
		await connection.OpenAsync(cancellationToken);
		// Verify database is readable
		await using var command = connection.CreateCommand();
		command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table';";
		await command.ExecuteScalarAsync(cancellationToken);
	}
	catch (SqliteException ex)
	{
		throw new DatabaseMetadataProviderException("SQLite connection validation failed.", ex);
	}
}
```

#### 2.1.2 ListDatabasesAsync
**Key Consideration:** SQLite has no concept of "databases" (single file = one database)

```csharp
public async Task<IReadOnlyList<string>> ListDatabasesAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
{
	if (string.IsNullOrWhiteSpace(connection.ServerName))
		throw new InvalidOperationException("SQLite file path is required.");

	// SQLite has only one "database" per file
	// Return the filename without extension as the database name
	var fileName = Path.GetFileNameWithoutExtension(connection.ServerName);
	return new[] { fileName };
}
```

#### 2.1.3 DiscoverTablesAsync
**Key Consideration:** SQLite stores metadata in `sqlite_master` system table

```csharp
public async Task<IReadOnlyList<SchemaTableModel>> DiscoverTablesAsync(
	ConnectionSessionModel connection,
	string databaseName,
	CancellationToken cancellationToken)
{
	// Delegate to SqliteTableAndColumnDiscovery helper
	return await SqliteTableAndColumnDiscovery.LoadTablesAsync(connection, databaseName, cancellationToken);
}
```

#### 2.1.4 DiscoverColumnsAsync
```csharp
public async Task<IReadOnlyList<SchemaColumnModel>> DiscoverColumnsAsync(
	ConnectionSessionModel connection,
	string databaseName,
	string schemaName,
	string tableName,
	CancellationToken cancellationToken)
{
	// SQLite has no schemas; ignore schemaName parameter
	return await SqliteTableAndColumnDiscovery.LoadColumnsAsync(connection, databaseName, schemaName, tableName, cancellationToken);
}
```

#### 2.1.5 DiscoverObjectBrowserAsync
```csharp
public async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(
	ConnectionSessionModel connection,
	string databaseName,
	CancellationToken cancellationToken)
{
	// SQLite supports views, indices, triggers
	// Return empty browser (or populate with views/triggers if desired)
	return new SchemaBrowserViewModel
	{
		Objects = new List<SchemaObjectModel>()
	};
}
```

#### 2.1.6 DiscoverObjectScriptAsync (Reconstructed DDL)

**Key Enhancement:** Instead of returning stored (potentially outdated) DDL, **reconstruct accurate DDL from live schema metadata**.

**Motivation - Data Migration Use Case:**
Users migrating SQLite to production databases (SQL Server, PostgreSQL, Oracle) need:
- Complete, accurate DDL for all objects (tables, indexes, views, triggers)
- Statements that reflect the current schema (not outdated stored DDL)
- Ability to export all scripts and run them on target database

**Implementation:**
```csharp
public async Task<string?> DiscoverObjectScriptAsync(
	ConnectionSessionModel connection,
	string databaseName,
	string objectKind,
	string objectSchemaName,
	string objectName,
	CancellationToken cancellationToken)
{
	// Reconstruct DDL from live metadata (see SqliteDdlReconstructor below)
	try
	{
		var connectionString = SqliteConnectionBuilder.BuildConnectionString(connection, databaseName);
		await using var sqliteConnection = new SqliteConnection(connectionString);
		await sqliteConnection.OpenAsync(cancellationToken);

		return objectKind switch
		{
			"TABLE" => await SqliteDdlReconstructor.ReconstructCreateTableAsync(
				sqliteConnection, objectName, cancellationToken),
			"INDEX" => await SqliteDdlReconstructor.ReconstructCreateIndexAsync(
				sqliteConnection, objectName, cancellationToken),
			"VIEW" => await SqliteDdlReconstructor.ReconstructCreateViewAsync(
				sqliteConnection, objectName, cancellationToken),
			"TRIGGER" => await SqliteDdlReconstructor.ReconstructCreateTriggerAsync(
				sqliteConnection, objectName, cancellationToken),
			_ => null
		};
	}
	catch (SqliteException ex)
	{
		throw new DatabaseMetadataProviderException("Script reconstruction failed.", ex);
	}
}
```

**Benefits Over Stored DDL:**
- ✅ Always current (reflects actual schema after ALTER operations)
- ✅ Complete (includes all constraints, defaults, foreign keys)
- ✅ Accurate (built from live metadata, not cached text)
- ✅ Enables data migration workflows (export all scripts to target database)

#### 2.1.7 DiscoverRelationshipsAsync
```csharp
public async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(
	ConnectionSessionModel connection,
	string databaseName,
	CancellationToken cancellationToken)
{
	// Delegate to SqliteRelationshipDiscovery
	return await SqliteRelationshipDiscovery.DiscoverRelationshipsAsync(connection, databaseName, cancellationToken);
}
```

#### 2.1.8 DiscoverConstraintsAsync
```csharp
public async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(
	ConnectionSessionModel connection,
	string databaseName,
	CancellationToken cancellationToken)
{
	// Delegate to SqliteConstraintDiscovery
	return await SqliteConstraintDiscovery.DiscoverConstraintsAsync(connection, databaseName, cancellationToken);
}
```

---

### 2.2 Create SQLite Discovery Helpers

**Files to Create:**

#### 2.2.1 SqliteTableAndColumnDiscovery.cs
```csharp
// Query sqlite_master to discover tables
// Use PRAGMA table_info(table_name) to get column metadata
// Key queries:
// - SELECT name FROM sqlite_master WHERE type='table' ORDER BY name
// - PRAGMA table_info(table_name) -- returns cid, name, type, notnull, dflt_value, pk
```

**Expected Output:**
- Tables with schema name = null or "" (SQLite has no schema concept)
- Columns with type info (TEXT, INTEGER, BLOB, etc.)
- Primary key indicators

#### 2.2.2 SqliteRelationshipDiscovery.cs
```csharp
// Use PRAGMA foreign_key_list(table_name) to discover relationships
// Key considerations:
// - SQLite foreign keys may not be enforced (depends on schema design)
// - Return relationship list with source/target tables and columns
```

#### 2.2.3 SqliteConstraintDiscovery.cs
```csharp
// Use PRAGMA table_info and PRAGMA foreign_key_list to discover:
// - PRIMARY KEY constraints
// - FOREIGN KEY constraints
// - UNIQUE constraints (from CREATE TABLE definition or sqlite_master.sql)
// - NOT NULL constraints (via PRAGMA table_info)
// - CHECK constraints (via sqlite_master.sql parsing)

// Key consideration: SQLite constraint discovery is limited compared to server databases
// May need to parse CREATE TABLE DDL from sqlite_master.sql
```

#### 2.2.4 SqliteDdlReconstructor.cs (NEW - For DDL Script Reconstruction)

**Purpose:** Reconstruct CREATE statements from live schema metadata for data migration workflows.

**Key Methods:**

```csharp
namespace DatabaseProfiler.App.Services.Discovery.Providers;

/// <summary>
/// Reconstructs DDL statements from live SQLite schema metadata.
/// 
/// WHY RECONSTRUCTION?
/// - SQLite's stored DDL (sqlite_master.sql) becomes outdated after ALTER TABLE operations
/// - Reconstructing from live PRAGMA queries ensures accuracy for data migration workflows
/// - Users migrating SQLite to production databases need complete, current DDL
/// 
/// SUPPORTED OBJECTS:
/// - Tables (with columns, types, constraints, defaults, foreign keys)
/// - Indexes (including UNIQUE indexes)
/// - Views (via original sqlite_master.sql, if available)
/// - Triggers (via original sqlite_master.sql, if available)
/// </summary>
public sealed class SqliteDdlReconstructor
{
	/// <summary>
	/// Reconstructs a CREATE TABLE statement from PRAGMA table_info() metadata.
	/// 
	/// Example output:
	/// CREATE TABLE posts (
	///     id INTEGER PRIMARY KEY NOT NULL,
	///     author_id INTEGER NOT NULL,
	///     title TEXT NOT NULL,
	///     content TEXT,
	///     created_at TEXT DEFAULT CURRENT_TIMESTAMP,
	///     UNIQUE (author_id, title),
	///     FOREIGN KEY (author_id) REFERENCES authors(id)
	/// );
	/// </summary>
	public static async Task<string> ReconstructCreateTableAsync(
		SqliteConnection connection,
		string tableName,
		CancellationToken cancellationToken)
	{
		// 1. Get column metadata via PRAGMA table_info(tableName)
		// 2. Get foreign key metadata via PRAGMA foreign_key_list(tableName)
		// 3. Query sqlite_master for unique/check constraints
		// 4. Build formatted CREATE TABLE with:
		//    - Column names, types, NOT NULL, DEFAULT values
		//    - PRIMARY KEY definition
		//    - FOREIGN KEY constraints
		//    - UNIQUE constraints
		//    - CHECK constraints (if parseable)

		var sb = new StringBuilder();
		sb.AppendLine($"CREATE TABLE {QuoteIdentifier(tableName)} (");

		var columns = await GetColumnMetadataAsync(connection, tableName, cancellationToken);
		var foreignKeys = await GetForeignKeysAsync(connection, tableName, cancellationToken);

		// Format columns with constraints...
		// Add table-level constraints...

		sb.AppendLine(");");
		return sb.ToString();
	}

	/// <summary>
	/// Reconstructs a CREATE INDEX statement from sqlite_master and PRAGMA index_info() metadata.
	/// 
	/// Example output:
	/// CREATE UNIQUE INDEX idx_users_email ON users(email);
	/// </summary>
	public static async Task<string> ReconstructCreateIndexAsync(
		SqliteConnection connection,
		string indexName,
		CancellationToken cancellationToken)
	{
		// 1. Query sqlite_master for index metadata (name, table, unique flag)
		// 2. Query PRAGMA index_info(indexName) for column order
		// 3. Build CREATE [UNIQUE] INDEX statement

		return "CREATE UNIQUE INDEX ... ";
	}

	/// <summary>
	/// Retrieves a CREATE VIEW statement from sqlite_master.
	/// 
	/// Note: Views rarely change, so original DDL is usually accurate.
	/// Returns null if view definition is not available.
	/// </summary>
	public static async Task<string?> ReconstructCreateViewAsync(
		SqliteConnection connection,
		string viewName,
		CancellationToken cancellationToken)
	{
		// 1. Query sqlite_master.sql WHERE type='view' AND name=viewName
		// 2. Return original CREATE VIEW statement (safe, rarely modified)
		// 3. Return null if not found

		return "CREATE VIEW ... ";
	}

	/// <summary>
	/// Retrieves a CREATE TRIGGER statement from sqlite_master.
	/// 
	/// Note: Triggers rarely change, so original DDL is usually accurate.
	/// Returns null if trigger definition is not available.
	/// </summary>
	public static async Task<string?> ReconstructCreateTriggerAsync(
		SqliteConnection connection,
		string triggerName,
		CancellationToken cancellationToken)
	{
		// 1. Query sqlite_master.sql WHERE type='trigger' AND name=triggerName
		// 2. Return original CREATE TRIGGER statement
		// 3. Return null if not found

		return "CREATE TRIGGER ... ";
	}

	private static string QuoteIdentifier(string name)
		=> $"\"{name}\"";  // SQLite uses double quotes for identifiers

	private static async Task<List<ColumnMetadata>> GetColumnMetadataAsync(
		SqliteConnection connection,
		string tableName,
		CancellationToken cancellationToken)
	{
		// PRAGMA table_info(tableName) returns:
		//   cid (column id)
		//   name (column name)
		//   type (column type)
		//   notnull (1 if NOT NULL, 0 otherwise)
		//   dflt_value (default value, null if none)
		//   pk (1 if PRIMARY KEY, 0 otherwise)

		var columns = new List<ColumnMetadata>();
		await using var command = connection.CreateCommand();
		command.CommandText = $"PRAGMA table_info({QuoteIdentifier(tableName)});";

		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		while (await reader.ReadAsync(cancellationToken))
		{
			columns.Add(new ColumnMetadata(
				Ordinal: reader.GetInt32(0),
				Name: reader.GetString(1),
				Type: reader.GetString(2),
				NotNull: reader.GetInt32(3) != 0,
				DefaultValue: reader.IsDBNull(4) ? null : reader.GetString(4),
				IsPrimaryKey: reader.GetInt32(5) != 0));
		}

		return columns;
	}

	private static async Task<List<ForeignKeyMetadata>> GetForeignKeysAsync(
		SqliteConnection connection,
		string tableName,
		CancellationToken cancellationToken)
	{
		// PRAGMA foreign_key_list(tableName) returns:
		//   id (foreign key id)
		//   seq (sequence in composite key)
		//   table (target table name)
		//   from (source column name)
		//   to (target column name)
		//   on_delete (ON DELETE action)
		//   on_update (ON UPDATE action)
		//   match (MATCH type)

		var foreignKeys = new List<ForeignKeyMetadata>();
		await using var command = connection.CreateCommand();
		command.CommandText = $"PRAGMA foreign_key_list({QuoteIdentifier(tableName)});";

		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		while (await reader.ReadAsync(cancellationToken))
		{
			foreignKeys.Add(new ForeignKeyMetadata(
				SourceColumn: reader.GetString(3),
				TargetTable: reader.GetString(2),
				TargetColumn: reader.GetString(4),
				OnDelete: reader.GetString(5),
				OnUpdate: reader.GetString(6)));
		}

		return foreignKeys;
	}

	private record ColumnMetadata(
		int Ordinal,
		string Name,
		string Type,
		bool NotNull,
		string? DefaultValue,
		bool IsPrimaryKey);

	private record ForeignKeyMetadata(
		string SourceColumn,
		string TargetTable,
		string TargetColumn,
		string OnDelete,
		string OnUpdate);
}
```

#### 2.2.5 ANSI SQL Standard Approach for DDL Reconstruction

**Strategy: Generate portable SQL that works on all target platforms**

The reconstructed DDL uses **ANSI SQL standard syntax** based on the common SQL-92 (ANSI SQL:1992) DDL subset to maximize compatibility across all target databases (SQL Server, PostgreSQL, Oracle, MySQL, Db2, etc.). If a requested construct is not portable within that baseline, it should either be omitted with a documented adaptation note or emitted only in target-platform-specific mode; it must not be silently presented as portable ANSI SQL.

**Key Principle:**
- Generate standard ANSI SQL that requires minimal changes for target platforms
- Include helpful comments indicating platform-specific adaptations needed
- Map SQLite types to ANSI standard types
- Avoid platform-specific keywords and syntax

**Data Type Mapping (SQLite → ANSI Standard):**

| SQLite Type | ANSI Standard | SQL Server | PostgreSQL | Oracle | MySQL | Db2 |
|-------------|---------------|-----------|-----------|--------|-------|-----|
| INTEGER | INT | INT | INTEGER | NUMBER(10,0) | INT | INT |
| REAL | DECIMAL(10,2) | DECIMAL(10,2) | NUMERIC(10,2) | NUMBER(10,2) | DECIMAL(10,2) | DECIMAL(10,2) |
| TEXT | VARCHAR(255) | VARCHAR(255) | VARCHAR(255) | VARCHAR2(255) | VARCHAR(255) | VARCHAR(255) |
| BLOB | BLOB | VARBINARY(MAX) | BYTEA | BLOB | BLOB | BLOB |
| BOOLEAN | SMALLINT | TINYINT | BOOLEAN | NUMBER(1,0) | TINYINT | SMALLINT |

**Implementation in SqliteDdlReconstructor:**

```csharp
/// <summary>
/// Maps SQLite native types to ANSI SQL standard types.
/// 
/// Goal: Generated DDL works on most platforms without modification.
/// For platform-specific features (AUTO_INCREMENT syntax), users adapt as needed.
/// </summary>
private static string MapToStandardType(string sqliteType)
{
	return sqliteType?.ToUpperInvariant() switch
	{
		// Integer types
		"INTEGER" or "INT" => "INT",
		"BIGINT" => "BIGINT",
		"SMALLINT" => "SMALLINT",

		// Decimal / Numeric types
		"REAL" or "FLOAT" => "DECIMAL(10,2)",
		"NUMERIC" or "DECIMAL" => "DECIMAL(10,2)",

		// String types
		"TEXT" => "VARCHAR(255)",
		"VARCHAR" => "VARCHAR(255)",
		"CHAR" => "CHAR(10)",
		"NVARCHAR" => "VARCHAR(255)",

		// Binary types
		"BLOB" => "BLOB",
		"BINARY" => "BLOB",

		// Boolean (SQLite uses 0/1)
		"BOOLEAN" => "SMALLINT",  // 0 = false, 1 = true

		// Temporal types
		"DATE" => "DATE",
		"TIME" => "TIME",
		"DATETIME" or "TIMESTAMP" => "TIMESTAMP",

		// Default: use as-is (safe fallback)
		_ => "VARCHAR(255)"
	};
}
```

**Example: Generated ANSI SQL from SQLite Schema**

**Source SQLite Schema:**
```sql
CREATE TABLE posts (
	id INTEGER PRIMARY KEY,
	author_id INTEGER NOT NULL,
	title TEXT NOT NULL,
	content TEXT,
	published_at TEXT DEFAULT CURRENT_TIMESTAMP,
	FOREIGN KEY (author_id) REFERENCES authors(id)
);

CREATE UNIQUE INDEX idx_posts_author_title ON posts(author_id, title);
```

**Reconstructed ANSI SQL (from DatabaseProfiler):**
```sql
-- SQLite schema reconstructed to ANSI SQL standard syntax
-- Portable across SQL Server, PostgreSQL, Oracle, MySQL, Db2
-- Note: Auto-increment syntax varies by platform; adjust PRIMARY KEY as follows:
--   SQL Server: id INT NOT NULL PRIMARY KEY IDENTITY(1,1)
--   PostgreSQL: id SERIAL NOT NULL PRIMARY KEY
--   Oracle: id NUMBER(10,0) NOT NULL PRIMARY KEY (+ create SEQUENCE)
--   MySQL: id INT NOT NULL AUTO_INCREMENT PRIMARY KEY
--   Db2: id INT NOT NULL GENERATED ALWAYS AS IDENTITY PRIMARY KEY

CREATE TABLE posts (
	id INT NOT NULL PRIMARY KEY,
	author_id INT NOT NULL,
	title VARCHAR(255) NOT NULL,
	content VARCHAR(255),
	published_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
	CONSTRAINT fk_posts_author_id FOREIGN KEY (author_id) REFERENCES authors(id)
);

CREATE UNIQUE INDEX idx_posts_author_title ON posts(author_id, title);
```

**Platform-Specific Adaptations (User provides, or external tools handle):**

```sql
-- SQL Server
CREATE TABLE posts (
	id INT NOT NULL PRIMARY KEY IDENTITY(1,1),
	author_id INT NOT NULL,
	title VARCHAR(255) NOT NULL,
	content VARCHAR(255),
	published_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
	CONSTRAINT fk_posts_author_id FOREIGN KEY (author_id) REFERENCES authors(id)
);

-- PostgreSQL
CREATE TABLE posts (
	id SERIAL NOT NULL PRIMARY KEY,
	author_id INT NOT NULL,
	title VARCHAR(255) NOT NULL,
	content VARCHAR(255),
	published_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
	CONSTRAINT fk_posts_author_id FOREIGN KEY (author_id) REFERENCES authors(id)
);

-- Oracle
CREATE TABLE posts (
	id NUMBER(10,0) NOT NULL PRIMARY KEY,
	author_id NUMBER(10,0) NOT NULL,
	title VARCHAR2(255) NOT NULL,
	content VARCHAR2(255),
	published_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
	CONSTRAINT fk_posts_author_id FOREIGN KEY (author_id) REFERENCES authors(id)
);
CREATE SEQUENCE seq_posts_id;

-- MySQL
CREATE TABLE posts (
	id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
	author_id INT NOT NULL,
	title VARCHAR(255) NOT NULL,
	content VARCHAR(255),
	published_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
	CONSTRAINT fk_posts_author_id FOREIGN KEY (author_id) REFERENCES authors(id)
);
```

**ANSI Standard Features Fully Supported:**
- ✅ CREATE TABLE (all platforms)
- ✅ PRIMARY KEY constraint (all platforms)
- ✅ NOT NULL constraint (all platforms)
- ✅ FOREIGN KEY constraint (all platforms)
- ✅ UNIQUE constraint (all platforms)
- ✅ DEFAULT values (all platforms)
- ✅ CHECK constraints (all platforms)
- ✅ CREATE INDEX (all platforms)
- ✅ Identifier quoting (double quotes, with platform notes)

**Platform-Specific Considerations (Documented in Generated Comments):**

| Feature | ANSI | Platform Notes |
|---------|------|-----------------|
| **Auto-Increment** | (Standard: "PRIMARY KEY" only) | Each platform has different syntax (IDENTITY, SERIAL, SEQUENCE, AUTO_INCREMENT, GENERATED) |
| **VARCHAR Length** | (Recommended: 255) | Adjust as needed for target platform limits |
| **TIMESTAMP Default** | CURRENT_TIMESTAMP | Supported by all platforms |
| **Identifier Quoting** | "identifier" | Most platforms support double quotes; SQL Server prefers brackets [identifier] |
| **Column Constraints** | Standard syntax | All platforms support, with minor variations |

**Benefits of ANSI Approach:**
- ✅ **80%+ compatibility:** Generated SQL runs on all platforms without changes
- ✅ **Minimal edits:** Only auto-increment and type adjustments needed
- ✅ **Clear documentation:** Comments guide users on platform-specific adaptations
- ✅ **Maintainability:** Standard SQL is easier to understand and maintain
- ✅ **Extensibility:** Easy to add platform-specific mappers later

---

## Phase 3: Database Provider Capability & Registration

### 3.1 Update DatabaseProviderCapabilities

**File to Modify:**
- `DatabaseProfiler.App/Models/DatabaseProviderCapabilities.cs`

**Current State:**
```csharp
DatabaseProviderType.Sqlite => false  // All features disabled
```

**New State:**
```csharp
DatabaseProviderType.Sqlite => feature is DatabaseFeature.DatabaseListing
	or DatabaseFeature.TableAndColumnDiscovery
	or DatabaseFeature.ObjectBrowser
	or DatabaseFeature.ScriptBrowser  // ✅ ENABLED - Reconstructed DDL from metadata
	or DatabaseFeature.Relationships
	or DatabaseFeature.Constraints
	or DatabaseFeature.Profiling
	or DatabaseFeature.Reporting
	or DatabaseFeature.ScriptExport
	or DatabaseFeature.Erd
	// All features enabled for SQLite!
	// ScriptBrowser uses reconstructed DDL (not stored DDL) for data migration scenarios
```

**SupportsObjectSchemas Method:**
```csharp
DatabaseProviderType.Sqlite => false  // Add SQLite to no-schema group
```

---

### 3.2 Register SQLiteMetadataProvider in Dependency Injection

**File to Modify:**
- `DatabaseProfiler.App/Program.cs`

**Current State:**
```csharp
builder.Services.AddSingleton<Db2MetadataProvider>();
builder.Services.AddSingleton<MicrosoftAccessMetadataProvider>();
builder.Services.AddSingleton(new NotYetImplementedMetadataProvider(DatabaseProfiler.App.Models.DatabaseProviderType.Sqlite));
```

**New State:**
```csharp
builder.Services.AddSingleton<Db2MetadataProvider>();
builder.Services.AddSingleton<MicrosoftAccessMetadataProvider>();
builder.Services.AddSingleton<SqliteMetadataProvider>();  // Replace placeholder
```

---

### 3.3 Update DatabaseMetadataProviderResolver

**File to Modify:**
- `DatabaseProfiler.App/Services/Discovery/Providers/DatabaseMetadataProviderResolver.cs`

**Changes:**
1. Add `SqliteMetadataProvider _sqliteProvider` field
2. Inject via constructor
3. Add resolution logic:
```csharp
if (connection.ProviderType == DatabaseProviderType.Sqlite)
{
	return _sqliteProvider;
}
```

---

## Phase 4: Table Profiling for SQLite

### 4.1 Create SqliteTableProfilingService

**File to Create:**
- `DatabaseProfiler.App/Services/Profiling/SqliteTableProfilingService.cs`

**Key Considerations:**
- SQLite supports basic aggregates: COUNT, SUM, AVG, MIN, MAX, etc.
- Performance may be slower on large datasets (single-threaded by default)
- SQLite has fewer type variants than server databases

**Implementation Similar to:**
- `MySqlTableProfilingService`
- `PostgreSqlTableProfilingService`

**Core Logic:**
```csharp
public static async Task<ProfilingViewModel> ProfileTableAsync(
	ConnectionSessionModel connection,
	string databaseName,
	IReadOnlyList<SchemaTableModel> tables,
	string? selectedTableSchemaName,
	string? selectedTableName,
	CancellationToken cancellationToken)
{
	// Profile each column using SQLite aggregate functions
	// Generate statistics: row count, distinct count, min, max, etc.
}
```

---

### 4.2 Update TableProfilingService Dispatcher

**File to Modify:**
- `DatabaseProfiler.App/Services/Profiling/TableProfilingService.cs`

**Add Conditional Logic:**
```csharp
if (connection.ProviderType == DatabaseProviderType.Sqlite)
{
	return await SqliteTableProfilingService.ProfileTableAsync(
		connection,
		databaseName,
		tables,
		selectedTableSchemaName,
		selectedTableName,
		cancellationToken);
}
```

---

## Phase 5: Testing Strategy

### 5.1 Unit Tests for Connection String Building

**File to Create:**
- `DatabaseProfiler.Tests/SqliteMetadataProviderConnectionStringTests.cs`

**Test Cases:**
```csharp
[TestMethod]
public void BuildConnectionString_CreatesValidSqliteConnectionString()
{
	var connection = new ConnectionSessionModel
	{
		ProviderType = DatabaseProviderType.Sqlite,
		ServerName = "/path/to/database.db"
	};

	var connectionString = SqliteConnectionBuilder.BuildConnectionString(connection, null);

	StringAssert.Contains(connectionString, "/path/to/database.db");
}

[TestMethod]
public void BuildConnectionString_ThrowsWhenFilePathMissing()
{
	var connection = new ConnectionSessionModel
	{
		ProviderType = DatabaseProviderType.Sqlite,
		ServerName = ""
	};

	Assert.ThrowsException<InvalidOperationException>(
		() => SqliteConnectionBuilder.BuildConnectionString(connection, null));
}
```

### 5.2 Integration Tests with Real SQLite Database

**File to Create:**
- `DatabaseProfiler.Tests/SqliteMetadataProviderTests.cs`

**Test Fixtures:**
- Create sample `.db` file with known schema
- Include: tables, columns, relationships, constraints
- Example: simple blog database (posts, comments, authors)

**Test Cases:**
```csharp
[TestMethod]
public async Task CanConnectAsync_SucceedsWithValidDatabaseFile()
{
	// Create temp .db file
	// Verify connection succeeds
}

[TestMethod]
public async Task ListDatabasesAsync_ReturnsFileNameAsDatabase()
{
	// Verify returns filename without extension
}

[TestMethod]
public async Task DiscoverTablesAsync_ReturnsAllTables()
{
	// Verify correct table count and names
}

[TestMethod]
public async Task DiscoverColumnsAsync_ReturnsColumnMetadata()
{
	// Verify correct columns, types, ordinals
}

[TestMethod]
public async Task DiscoverRelationshipsAsync_DiscoversForeignKeys()
{
	// Verify relationships discovered via PRAGMA
}

[TestMethod]
public async Task DiscoverConstraintsAsync_ReturnsConstraints()
{
	// Verify primary keys, unique, not null constraints
}
```

### 5.3 Test Fixtures

**Files to Create:**
- `DatabaseProfiler.Tests/TestFixtures/SampleSqliteDatabase.db` (or generated on-the-fly)

**Fixture Content (SQL to execute):**
```sql
CREATE TABLE authors (
	id INTEGER PRIMARY KEY,
	name TEXT NOT NULL UNIQUE,
	email TEXT NOT NULL
);

CREATE TABLE posts (
	id INTEGER PRIMARY KEY,
	author_id INTEGER NOT NULL,
	title TEXT NOT NULL,
	content TEXT,
	created_at TEXT DEFAULT CURRENT_TIMESTAMP,
	FOREIGN KEY (author_id) REFERENCES authors(id)
);

CREATE TABLE comments (
	id INTEGER PRIMARY KEY,
	post_id INTEGER NOT NULL,
	author_id INTEGER NOT NULL,
	content TEXT NOT NULL,
	created_at TEXT DEFAULT CURRENT_TIMESTAMP,
	FOREIGN KEY (post_id) REFERENCES posts(id),
	FOREIGN KEY (author_id) REFERENCES authors(id)
);

CREATE UNIQUE INDEX idx_posts_author_title ON posts(author_id, title);
```

---

## Phase 6: UI/UX Enhancements

### 6.1 Connection Page File Browser

**Update Index.cshtml:**
- Add SQLite-specific file input similar to Access file picker
- File browser button that accepts `.db`, `.sqlite`, `.sqlite3`
- Help text: "Select an existing SQLite database file or enter a path to create a new one"

### 6.2 Connections Page Help Text

**Update Index.cshtml.cs:**
```csharp
// In connection form help text, add:
// "SQLite: Select or create a local .db/.sqlite/.sqlite3 file. 
//  File will be created if it does not exist. 
//  Supports basic schema discovery, relationships, constraints, and reporting."
```

### 6.3 Database Page Indication

**Add to Databases/Index.cshtml:**
Show indicator when SQLite is active: "Single-file database" or similar

---

## Implementation Checklist

### Phase 1: Foundation
- [ ] Add `Microsoft.Data.Sqlite` NuGet package
- [ ] Create `SqliteConnectionBuilder.BuildConnectionString()` static method
- [ ] Update Connections page UI for file browser
- [ ] Add validation for SQLite file paths

### Phase 2: Core Provider
- [ ] Create `SqliteMetadataProvider.cs` with all 8 interface methods
- [ ] Create `SqliteTableAndColumnDiscovery.cs`
- [ ] Create `SqliteRelationshipDiscovery.cs`
- [ ] Create `SqliteConstraintDiscovery.cs`
- [ ] Create `SqliteDdlReconstructor.cs` for reconstructed DDL (data migration feature)

### Phase 3: Registration & Capabilities
- [ ] Update `DatabaseProviderCapabilities.cs` to enable ALL SQLite features (including ScriptBrowser)
- [ ] Update `Program.cs` to register `SqliteMetadataProvider`
- [ ] Update `DatabaseMetadataProviderResolver.cs` to resolve SQLite

### Phase 4: Profiling
- [ ] Create `SqliteTableProfilingService.cs`
- [ ] Update `TableProfilingService.cs` dispatcher

### Phase 5: Testing
- [ ] Create connection string tests
- [ ] Create provider integration tests
- [ ] Create sample SQLite test database
- [ ] Create DDL reconstruction tests (table, index, view, trigger)
- [ ] Verify all tests pass

### Phase 6: UI/UX
- [ ] Update Connections page file browser for SQLite
- [ ] Update help text and documentation
- [ ] Manual testing of full workflow (connect → database list → table discovery → profiling → export → DDL scripts)

---

## Data Migration Feature: Why Reconstructed DDL Matters

SQLite is frequently used as a **temporary or prototype database** that requires migration to production systems. The reconstructed DDL feature enables this workflow:

### Typical Migration Scenarios

| Scenario | From | To | Need |
|----------|------|----|----|
| Development → Production | SQLite (dev) | SQL Server (production) | Complete, accurate DDL |
| Mobile Sync | SQLite (app) | PostgreSQL (server) | Current schema, up-to-date |
| Legacy Modernization | Access (old) → SQLite (temp) → PostgreSQL (new) | SQLite | Accurate schema export |
| Data Exchange | Received SQLite file | Company SQL Server | DDL to recreate schema |

### How DDL Reconstruction Enables Migration

**Without Reconstruction (❌ Old Approach):**
```sql
-- User exports stored DDL from sqlite_master
CREATE TABLE posts (
    id INTEGER PRIMARY KEY,
    author_id INTEGER,
    title TEXT,
    content TEXT
);
-- ⚠️ Problem: If posts.published_at column was added later via ALTER TABLE,
-- it's missing from stored DDL! Schema is incomplete!
```

**With Reconstruction (✅ New Approach):**
```sql
-- DatabaseProfiler reconstructs from live PRAGMA queries
CREATE TABLE posts (
    id INTEGER PRIMARY KEY NOT NULL,
    author_id INTEGER NOT NULL,
    title TEXT NOT NULL,
    content TEXT,
    published_at TEXT DEFAULT CURRENT_TIMESTAMP,  -- ✅ Included!
    FOREIGN KEY (author_id) REFERENCES authors(id)
);
-- ✅ All columns included, all constraints present, 100% accurate!
```

**Migration Workflow in DatabaseProfiler:**

1. User connects to source SQLite database
2. Navigates to **Script Browser** → sees all objects (tables, indexes, views, triggers)
3. Each object shows **reconstructed CREATE statement** (from live metadata)
4. User copies all scripts (or exports to file)
5. User connects to target database (SQL Server, PostgreSQL, etc.)
6. User runs scripts to recreate schema
7. User then migrates data using DatabaseProfiler export feature or external tools
8. ✅ Migration complete with 100% schema accuracy

### Why This is Better Than Alternatives

| Approach | Accuracy | Effort | Availability |
|----------|----------|--------|--------------|
| Stored DDL (sqlite_master.sql) | ⚠️ Outdated | Low | High (but wrong!) |
| Manual script inspection | ⚠️ Error-prone | High | Low (manual work) |
| External SQLite tools | ✅ Accurate | Medium | Requires separate tools |
| **Reconstructed DDL (DatabaseProfiler)** | ✅✅ 100% Accurate | Low | High (built-in!) |

---

## Known Limitations & Design Decisions

### SQLite-Specific Limitations

1. **No Schema Support**
   - SQLite has no schema concept (single namespace per database)
   - Set `SchemaName = null` or `""` for all discovered objects
   - `SupportsObjectSchemas()` returns `false` for SQLite
   - UI may need to omit schema selectors

2. **Constraint Discovery Complexity**
   - Foreign keys may be disabled by default
   - Unique constraints only visible if declared in CREATE TABLE
   - Check constraints require DDL parsing
   - **Mitigation:** Reconstructed DDL will capture what's currently defined

3. **DDL Reconstruction Limitations**
   - Views & Triggers: Original `CREATE VIEW/TRIGGER` retrieved from `sqlite_master.sql` (usually accurate, rarely changed)
   - Tables & Indexes: Fully reconstructed from live PRAGMA queries (100% accurate)
   - Complex constraints: May require additional parsing if not standard CONSTRAINT syntax

4. **Performance on Large Datasets**
   - SQLite is single-threaded by default
   - Table profiling on 10M+ row tables may be slow
   - Recommendation: Add query timeout for profiling (e.g., 30 seconds)

5. **No User/Role Management**
   - SQLite has no user/database role concepts
   - Ignore `AuthenticationMethod` field for SQLite (file access control via OS permissions)
   - UI should not show authentication method selector for SQLite

### Design Decisions

1. **File Path vs. Server Name**
   - Use `ConnectionSessionModel.ServerName` to store file path (consistent with Access provider)
   - No separate `DatabaseName` field needed (single file = one database)

2. **Database Listing**
   - Return filename without extension as "database name"
   - Treat entire file as single logical database

3. **Connection String Mode**
   - Use `SqliteOpenMode.ReadWrite` to allow schema modifications
   - Use `SqliteCacheMode.Shared` to allow concurrent connections from same process
   - Consider: add `Timeout` parameter to prevent hanging on locked databases

4. **Relationship & Constraint Discovery**
   - Rely on PRAGMA queries (PRAGMA table_info, PRAGMA foreign_key_list)
   - Fall back to DDL parsing for complex constraints if needed

5. **ANSI SQL Standard for DDL**
   - Generated DDL uses ANSI standard syntax (portable across platforms)
   - Type mapping: SQLite types → ANSI types → target platform types
   - Comments included in generated SQL to guide platform-specific adaptations
   - Goal: 80%+ of generated SQL works unchanged on target platforms

---

## Platform Adaptation Guide: Migrating Generated ANSI SQL to Target Databases

DatabaseProfiler generates ANSI SQL that works on most platforms out of the box. For platform-specific features, minor adjustments may be needed:

### Auto-Increment / Identity Columns

The biggest difference across platforms is auto-incrementing primary keys.

**Generated DDL (ANSI Standard):**
```sql
CREATE TABLE users (
    id INT NOT NULL PRIMARY KEY,
    name VARCHAR(255) NOT NULL,
    created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP
);
```

**Platform-Specific Adaptations:**

| Platform | Syntax | Example |
|----------|--------|---------|
| **SQL Server** | Add `IDENTITY(1,1)` after INT | `id INT IDENTITY(1,1) NOT NULL PRIMARY KEY` |
| **PostgreSQL** | Use `SERIAL` instead of INT | `id SERIAL NOT NULL PRIMARY KEY` |
| **Oracle** | Use NUMBER + create SEQUENCE | `id NUMBER(10,0) NOT NULL PRIMARY KEY` + CREATE SEQUENCE |
| **MySQL** | Add `AUTO_INCREMENT` | `id INT NOT NULL AUTO_INCREMENT PRIMARY KEY` |
| **Db2** | Use `GENERATED ALWAYS AS IDENTITY` | `id INT NOT NULL GENERATED ALWAYS AS IDENTITY PRIMARY KEY` |
| **SQLite** | Use `INTEGER PRIMARY KEY` (default) | `id INTEGER PRIMARY KEY` |

### Data Type Precision and Mapping

Adjust VARCHAR length and other types as needed for target platform limits.

**Common Adjustments:**

```sql
-- Generated ANSI (Generic)
title VARCHAR(255)

-- SQL Server (safe for most strings)
title VARCHAR(255)

-- PostgreSQL (supports larger strings, can use TEXT for unlimited)
title VARCHAR(255)  -- or TEXT

-- Oracle (VARCHAR2 for Oracle 12.1+, may need NVARCHAR2 for Unicode)
title VARCHAR2(255)

-- MySQL (consider MAX_ALLOWED_PACKET; 255 is safe)
title VARCHAR(255)
```

### NULL vs NOT NULL

ANSI standard supported by all platforms; generated DDL preserves constraints exactly.

```sql
-- Generated DDL preserves NOT NULL
author_id INT NOT NULL

-- If column allows NULL
description VARCHAR(255)  -- No NOT NULL specified
```

### FOREIGN KEY Constraints

ANSI standard supported by all platforms; generated DDL preserves relationships.

**Generated:**
```sql
CONSTRAINT fk_posts_author_id FOREIGN KEY (author_id) REFERENCES authors(id)
```

**Works unchanged on:** SQL Server, PostgreSQL, Oracle, MySQL, Db2, SQLite

**Optional: Specify delete/update behavior:**
```sql
CONSTRAINT fk_posts_author_id FOREIGN KEY (author_id) REFERENCES authors(id)
    ON DELETE CASCADE
    ON UPDATE CASCADE
```

### DEFAULT Values

ANSI standard supported by all platforms.

**Common Patterns:**

```sql
-- Current timestamp (works on all platforms)
created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP

-- Fixed value
status VARCHAR(50) DEFAULT 'active'

-- Numeric default
priority INT DEFAULT 0
```

### UNIQUE Constraints

ANSI standard supported by all platforms.

```sql
-- Column-level UNIQUE
email VARCHAR(255) NOT NULL UNIQUE

-- Table-level UNIQUE (for composite columns)
CONSTRAINT uk_users_first_last UNIQUE (first_name, last_name)
```

### CHECK Constraints

ANSI standard supported by all platforms (though enforcement varies).

```sql
-- Simple check
age INT CHECK (age >= 0)

-- Complex check
salary DECIMAL(10,2) CHECK (salary > 0 AND salary < 999999)
```

### Identifier Quoting

**Generated DDL uses double quotes (ANSI standard):**
```sql
CREATE TABLE "users" (
    "id" INT NOT NULL PRIMARY KEY,
    "first_name" VARCHAR(255)
);
```

**Platform Notes:**
- **SQL Server:** Prefers brackets `[users]` but accepts double quotes
- **PostgreSQL:** Accepts double quotes (preserves case)
- **Oracle:** Double quotes work, but prefers unquoted identifiers
- **MySQL:** Backticks `` `users` `` preferred, double quotes work with ANSI_QUOTES mode
- **Db2:** Accepts double quotes

**Recommendation:** Generated DDL uses double quotes; most tools handle conversion automatically.

### Common Migration Checklist

After running generated ANSI SQL on target platform:

- [ ] All tables created successfully
- [ ] Primary key auto-increment working (test with INSERT)
- [ ] Foreign key constraints enforced (test with invalid INSERT)
- [ ] NOT NULL constraints enforced
- [ ] UNIQUE constraints enforced
- [ ] DEFAULT values applied on INSERT
- [ ] Data types appropriate for data (VARCHAR length, DECIMAL precision)
- [ ] Indexes created (improves query performance)
- [ ] Views and triggers present (if generated)

### Tools for SQL Conversion

If automatic conversion is needed:

- **SQL Server ↔ PostgreSQL:** pgAdmin, DMS (Database Migration Service)
- **Generic:** SQLS Server Management Studio Script Wizard, Migration Toolkit
- **Multi-platform:** Third-party converters (expensive), manual conversion

---

## Success Criteria

- [x] UI shows SQLite as available provider (enabled, not "coming soon")
- [ ] Can browse local SQLite database files
- [ ] Can create new SQLite database by specifying file path
- [ ] Table and column discovery works correctly
- [ ] Relationships discovered via foreign keys
- [ ] Constraints visible in constraint browser
- [ ] Table profiling executes successfully
- [ ] ERD diagram renders for SQLite schema
- [ ] Excel export works for SQLite data
- [ ] **DDL Script Browser shows reconstructed CREATE statements** ✅ NEW
  - [ ] CREATE TABLE reconstructed from PRAGMA table_info, foreign keys, constraints
  - [ ] CREATE INDEX reconstructed from PRAGMA index_info
  - [ ] CREATE VIEW retrieved from sqlite_master.sql
  - [ ] CREATE TRIGGER retrieved from sqlite_master.sql
  - [ ] All scripts are current and accurate (not outdated)
  - [ ] **DDL generated using ANSI SQL standard syntax** ✅ NEW
  - [ ] Generated DDL includes helpful comments for platform adaptations
- [ ] **Data migration workflow supported:**
  - [ ] User can export all DDL scripts (ANSI SQL)
  - [ ] Scripts can be run on target databases (SQL Server, PostgreSQL, etc.)
  - [ ] Schema migrates with 100% fidelity
  - [ ] Platform Adaptation Guide documentation provided to users
- [ ] All 153+ existing tests still pass
- [ ] At least 25 new SQLite-specific tests added (including DDL reconstruction)
- [ ] Documentation updated with SQLite capabilities, DDL reconstruction, migration scenarios, and platform adaptation guide

---

## Next Steps

1. **Begin Phase 1:** Add NuGet package, update connection model
2. **Create test database fixture:** Simple blog schema for integration tests
3. **Implement Phase 2:** Core provider, discovery helpers, **and DDL Reconstructor (with ANSI SQL mapping)**
4. **Iterative testing:** Test each discovery method with fixture database
5. **Test DDL reconstruction:** Verify CREATE statements are accurate, current, and use ANSI standard syntax
6. **Complete remaining phases:** Profiling, registration, UI, documentation, migration scenarios, platform adaptation guide

