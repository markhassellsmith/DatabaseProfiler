# SQLite Provider Implementation Plan

## Overview

This document outlines the implementation strategy for adding SQLite support to DatabaseProfiler as the first file-based provider. SQLite is strategically valuable for development, testing, and embedded scenarios, and its implementation will establish patterns for future file-based database providers.

**Target Timeline:** 2-3 weeks
**Complexity:** Low to Medium (file-based architecture differs from server-based providers)
**Primary Blocker:** None (NuGet package already available)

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

#### 2.1.6 DiscoverObjectScriptAsync
```csharp
public async Task<string?> DiscoverObjectScriptAsync(
	ConnectionSessionModel connection,
	string databaseName,
	string objectKind,
	string objectSchemaName,
	string objectName,
	CancellationToken cancellationToken)
{
	// SQLite stores DDL in sqlite_master.sql
	// Return NULL for now (optional feature)
	return null;
}
```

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
	or DatabaseFeature.Relationships
	or DatabaseFeature.Constraints
	or DatabaseFeature.Profiling
	or DatabaseFeature.Reporting
	or DatabaseFeature.ScriptExport
	or DatabaseFeature.Erd
	// Note: ScriptBrowser omitted (limited DDL support in SQLite)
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

### Phase 3: Registration & Capabilities
- [ ] Update `DatabaseProviderCapabilities.cs` to enable SQLite features
- [ ] Update `Program.cs` to register `SqliteMetadataProvider`
- [ ] Update `DatabaseMetadataProviderResolver.cs` to resolve SQLite

### Phase 4: Profiling
- [ ] Create `SqliteTableProfilingService.cs`
- [ ] Update `TableProfilingService.cs` dispatcher

### Phase 5: Testing
- [ ] Create connection string tests
- [ ] Create provider integration tests
- [ ] Create sample SQLite test database
- [ ] Verify all tests pass

### Phase 6: UI/UX
- [ ] Update Connections page file browser for SQLite
- [ ] Update help text and documentation
- [ ] Manual testing of full workflow (connect → database list → table discovery → profiling → export)

---

## Known Limitations & Design Decisions

### SQLite-Specific Limitations

1. **No Schema Support**
   - SQLite has no schema concept (single namespace per database)
   - Set `SchemaName = null` or `""` for all discovered objects
   - `SupportsObjectSchemas()` returns `false` for SQLite
   - UI may need to omit schema selectors

2. **Limited Constraint Discovery**
   - Foreign keys may be disabled by default
   - Unique constraints only visible if declared in CREATE TABLE
   - Check constraints require DDL parsing
   - Recommendation: Document limitations in help text

3. **Limited Object Scripting**
   - SQLite stores DDL in `sqlite_master.sql`, but it's the original CREATE statement only
   - Modifications aren't tracked (unlike stored procedures in server databases)
   - Script discovery feature will be minimal or omitted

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
- [ ] All 153+ existing tests still pass
- [ ] At least 20 new SQLite-specific tests added
- [ ] Documentation updated with SQLite capabilities & limitations

---

## Next Steps

1. **Begin Phase 1:** Add NuGet package, update connection model
2. **Create test database fixture:** Simple blog schema for integration tests
3. **Implement Phase 2:** Core provider and discovery helpers
4. **Iterative testing:** Test each discovery method with fixture database
5. **Complete remaining phases:** Profiling, registration, UI, documentation

