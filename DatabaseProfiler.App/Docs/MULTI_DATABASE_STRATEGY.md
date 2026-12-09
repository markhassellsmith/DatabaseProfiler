# Multi-Database Support Strategy

## Executive Summary

Database Profiler can be extended to connect to and report on databases beyond SQL Server. The current user interface, report generation, background jobs, relationship model, ERD generation, and ZIP export workflow are useful foundations for a multi-database product. However, database connectivity, metadata discovery, table profiling, object-script retrieval, and DDL generation are currently tied directly to SQL Server and T-SQL.

The recommended approach is to evolve the application in stages rather than replace it with a generic data tool. First, isolate SQL Server behind provider interfaces while preserving existing behavior. Then add a second provider to prove the architecture. PostgreSQL is the recommended first non-SQL Server provider because it is widely used, has a mature .NET driver, and exercises important differences in schemas, catalogs, types, quoting, and SQL dialects. Oracle can follow once the provider boundary and type system are proven.

The goal is not to force every database engine to offer identical features. Instead, the application should expose a common set of core features and explicitly advertise optional capabilities per provider.

## Strategic Goals

1. Preserve all current SQL Server behavior while introducing provider abstraction.
2. Support schema browsing, column browsing, relationship discovery, profiling, and Excel reporting through common domain models.
3. Isolate provider-specific SQL, connection-string construction, identifiers, type mapping, and authentication.
4. Make unsupported operations visible rather than silently producing incomplete results.
5. Add providers incrementally without requiring changes throughout the Razor Pages and reporting layers.
6. Keep database credentials in secure storage appropriate for the deployment model.
7. Provide deterministic tests for providers without requiring a live database for every test run.

## Non-Goals for the First Release

- Replacing Razor Pages or the current user interface.
- Building a universal SQL parser or cross-database DDL translator.
- Guaranteeing that every provider supports every SQL Server feature.
- Automatically translating arbitrary stored procedures, functions, or triggers between dialects.
- Making deployment of optional database-specific stored procedures mandatory.
- Supporting every ODBC or JDBC-compatible database through an untested generic connector.

## Current Coupling to SQL Server

The following areas need to be separated from SQL Server-specific implementation details:

- `ConnectionSessionModel.BuildConnectionString()` uses `SqlConnectionStringBuilder`.
- `SchemaDiscoveryService` creates `SqlConnection` instances directly and queries SQL Server `sys.*` catalog views.
- `TableProfilingService` creates `SqlConnection` instances directly, generates SQL Server-specific profiling queries, and can invoke `dbo.usp_ProfileTable`.
- Database enumeration uses `sys.databases`.
- Table, column, constraint, index, function, stored procedure, and user-defined-type discovery depend on SQL Server system objects.
- Script retrieval and table DDL generation assume T-SQL and SQL Server type names.
- Relationship inference assumes SQL Server identifiers and metadata behavior.
- The connection UI exposes SQL Server authentication concepts.
- The project directly references `Microsoft.Data.SqlClient` in `DatabaseProfiler.App.csproj`.

The existing domain and presentation models are a good starting point, but they should be reviewed for hidden SQL Server assumptions. For example, a model field named `DatabaseName` may represent an Oracle service/schema combination differently from a PostgreSQL database plus schema.

## Target Architecture

### 1. Provider-neutral connection context

Introduce a connection model that stores:

- Provider type
- Server or host
- Port
- Database or service name
- Schema name, where applicable
- Authentication type
- User name
- Credential reference or password
- Provider-specific settings
- TLS and certificate settings
- Timeout values

Do not expose a provider's raw connection string as the application's primary model. Each provider should validate options and build its own connection string using the provider's official builder.

### 2. Provider contract

A core provider interface should own database-specific work. A practical initial shape is:

- `CanConnectAsync`
- `ListDatabasesAsync`
- `ListSchemasAsync`
- `DiscoverTablesAsync`
- `DiscoverColumnsAsync`
- `DiscoverRelationshipsAsync`
- `DiscoverViewsAsync`
- `DiscoverRoutinesAsync`
- `GetObjectScriptAsync`
- `ProfileTableAsync`

Interfaces can be split into smaller focused contracts where a provider supports only part of the product. For example, a `IDatabaseMetadataProvider` and `ITableProfilingProvider` are easier to evolve than a single large interface.

### 3. Provider capabilities

Each provider should declare capabilities used by both the backend and UI. Suggested capabilities include:

- Multiple databases
- Schemas
- Views
- Stored procedures
- Functions
- Packages
- User-defined types
- Native DDL retrieval
- Explicit foreign keys
- Relationship suggestions
- Data profiling
- Frequency analysis
- TLS configuration
- Integrated authentication
- Read-only connection validation

Pages should hide, disable, or explain unsupported operations based on capabilities. The backend must still enforce capability checks; UI filtering alone is not sufficient.

### 4. Provider-neutral metadata models

Continue using application-owned models for tables, columns, relationships, profiles, and reports. Extend them with provider-neutral information such as:

- Provider type
- Native type name
- Normalized logical type category
- Precision, scale, and length
- Database or service qualifier
- Schema qualifier
- Identifier case behavior
- Nullable, identity/auto-increment, computed/generated, and default-value metadata

Keep SQL Server-only metadata in a provider-specific extension or normalize it before returning it to the application layer.

### 5. Type normalization

Define stable logical type categories for cross-provider UI and reporting, for example:

- Text
- Character
- Integer
- Decimal
- Floating point
- Boolean
- Date
- Time
- Date/time
- Binary
- JSON/XML
- Identifier/UUID
- Geometry/spatial
- Other

Each provider must map its native types to the logical model. Reports should show both the normalized category and native type definition where useful.

### 6. Quoting and SQL dialect isolation

No Razor Page, report service, or common model should construct provider-specific SQL. Put the following in provider implementations or helpers:

- Identifier quoting
- Parameter placeholders
- Limit and offset syntax
- Schema/object qualification
- Catalog queries
- Date, time, numeric, and string handling
- Metadata privilege requirements
- Data profiling queries

When generating scripts, distinguish between:

- Native DDL returned by the provider/database
- Reconstructed DDL created from metadata
- Provider-specific export files or syntax

Never label reconstructed DDL as guaranteed lossless.

### 7. Dependency injection and provider factory

Replace direct service registration of the concrete SQL Server implementations with provider registration through dependency injection. A provider factory should resolve an implementation from the selected provider type and then provide it to orchestrating services.

The application layer should depend on interfaces. `Microsoft.Data.SqlClient` usage should remain inside the SQL Server provider implementation, with equivalent provider packages isolated in their own implementations.

## Connector Strategy

Use official or widely adopted managed ADO.NET connectors whenever possible. Add a connector as a NuGet dependency only when its provider implementation is added; do not install every package into the main application preemptively.

### Where to obtain connectors

The following locations were verified on 28 November 2026. Package links, rather than versions embedded in this document, should be treated as the source of truth because connector releases change independently of this application.

| Database | Recommended connector | Where to get it | Install command | Notes |
| --- | --- | --- | --- | --- |
| SQL Server / Azure SQL | `Microsoft.Data.SqlClient` | [NuGet](https://www.nuget.org/packages/Microsoft.Data.SqlClient) · [Microsoft documentation](https://learn.microsoft.com/dotnet/api/microsoft.data.sqlclient) | `dotnet add package Microsoft.Data.SqlClient` | Already used by this project. It is Microsoft's current SQL Server and Azure SQL provider; keep it rather than returning to legacy `System.Data.SqlClient`. |
| PostgreSQL | `Npgsql` | [NuGet](https://www.nuget.org/packages/Npgsql) · [Npgsql website](https://www.npgsql.org/) | `dotnet add package Npgsql` | Recommended first new connector. It is managed, asynchronous, cross-platform, and exposes broad PostgreSQL type support. |
| Oracle Database | `Oracle.ManagedDataAccess.Core` | [NuGet](https://www.nuget.org/packages/Oracle.ManagedDataAccess.Core) · [Oracle installation guide](https://docs.oracle.com/en/database/oracle/oracle-database/23/odpnt/InstallODPCore.html) | `dotnet add package Oracle.ManagedDataAccess.Core` | Oracle's fully managed ODP.NET Core provider. Oracle documents NuGet as the cross-platform installation path. Do not use the legacy .NET Framework-only `Oracle.ManagedDataAccess` package in this application. |
| MySQL | `MySqlConnector` | [NuGet](https://www.nuget.org/packages/MySqlConnector) · [Connector website](https://mysqlconnector.net/) | `dotnet add package MySqlConnector` | Primary recommendation for MySQL-family databases because of its .NET-focused asynchronous ADO.NET API. It also supports MariaDB and several MySQL-compatible cloud databases. |
| MySQL, Oracle vendor alternative | `MySql.Data` | [NuGet](https://www.nuget.org/packages/MySql.Data/) | `dotnet add package MySql.Data` | Oracle's official MySQL Connector/NET. Evaluate rather than combine with `MySqlConnector`; the two packages expose overlapping connection types and should have one explicit winner for the product. |
| MariaDB | `MySqlConnector` | [NuGet](https://www.nuget.org/packages/MySqlConnector) · [Supported servers](https://mysqlconnector.net/) | `dotnet add package MySqlConnector` | Uses the MySQL wire protocol. Test MariaDB-specific catalog, DDL, generated-column, and routine behavior separately rather than assuming it is identical to MySQL. |
| SQLite | `Microsoft.Data.Sqlite` | [NuGet](https://www.nuget.org/packages/Microsoft.Data.Sqlite) · [Microsoft documentation](https://learn.microsoft.com/dotnet/standard/data/sqlite/) | `dotnet add package Microsoft.Data.Sqlite` | Useful for local development, demonstrations, and contract testing. It does not represent server-database schemas well enough to be the only test provider. |
| Microsoft Access (.accdb, .mdb) | `System.Data.OleDb` with Microsoft Access Database Engine (ACE) OLE DB provider | [NuGet](https://www.nuget.org/packages/System.Data.OleDb/) · [Access Database Engine](https://www.microsoft.com/en-us/download/details.aspx?id=54920) | `dotnet add package System.Data.OleDb` | Supports modern `.accdb` and legacy `.mdb` files through ACE on Windows. Validate x64 driver availability, provider version (`Microsoft.ACE.OLEDB.12.0` or `16.0`), and file-locking behavior before marking this provider supported. |
| IBM Db2 LUW | `Net.IBM.Data.Db2` and platform package, if required | [NuGet](https://www.nuget.org/packages/Net.IBM.Data.Db2/) · [IBM Community Edition](https://www.ibm.com/products/db2-database/developer) | `dotnet add package Net.IBM.Data.Db2` | Practical third-party relational provider. Focus initial support on Db2 LUW (Linux/UNIX/Windows). The Windows Community Edition is free for development, testing, learning, and small-production use, with a 16 GB memory and 4-core limit. Db2 i and Db2 for z/OS are separate targets. Review IBM's current license terms and Db2 Connect requirements. |
| SAP HANA | SAP HANA ADO.NET provider included with the SAP HANA client | [SAP HANA .NET provider documentation](https://help.sap.com/docs/HANA_CLOUD_DATABASE/f1b440ded6144a54ada97ff95dac7adf/bd3548f9c00845849fe4d883148974d1.html) | Install/select the .NET Core provider through the SAP HANA client installation | A native-client dependency differs from NuGet-only providers and must be packaged and verified for each deployment platform. |
| Snowflake | `Snowflake.Data` | [NuGet](https://www.nuget.org/packages/Snowflake.Data/) | `dotnet add package Snowflake.Data` | Potential future data-warehouse provider, not a direct substitute for relational schema profiling until warehouse-specific semantics are designed. |
| ODBC-compatible databases | `System.Data.Odbc` plus the database's native ODBC driver | [NuGet](https://www.nuget.org/packages/System.Data.Odbc/) | `dotnet add package System.Data.Odbc` | Fallback only. Installing the NuGet package is not enough: a matching 64-bit ODBC driver and configuration must exist on every deployment host. ODBC still requires database-specific discovery SQL. |

### Installing a connector in Visual Studio

For this solution, the preferred workflow is:

1. Right-click `DatabaseProfiler.App` in Solution Explorer.
2. Select **Manage NuGet Packages**.
3. Search for the exact package name above.
4. Confirm the package owner, framework compatibility, release status, and dependencies.
5. Install the selected package into the provider project that contains the connector-specific implementation.

The equivalent .NET CLI commands are shown in the table. Commands should be run from `DatabaseProfiler.App` or with an explicit `--project` path. Do not specify a package version from this strategy document; select and record a reviewed version in the project file or central package-management file.

### ADO.NET packages versus EF Core packages

Entity Framework Core is not required for this architecture. Packages with names such as `Npgsql.EntityFrameworkCore.PostgreSQL` provide ORM integration on top of a lower-level connector. Database Profiler should generally reference the ADO.NET package shown in the table so that provider code can execute catalog and profiling queries directly through `DbConnection`, `DbCommand`, and `DbDataReader`.

The main provider classes should use ADO.NET's common abstractions where practical, while connection-string builders, parameters, exception translation, and specialized features remain inside the database-specific provider implementation.

### Connector selection checklist

Connector availability is necessary but not sufficient. Most implementation work remains in catalog discovery, SQL generation, privilege requirements, metadata normalization, and testing against real database versions.

Before selecting a connector version, review its:

- Compatibility with the application's `net10.0` target
- License and redistribution terms
- Package owner and supply-chain provenance
- Maintenance, vulnerability, and security status
- Supported target database versions
- Native dependency and deployment-platform requirements
- TLS and certificate-validation support
- Authentication modes, including cloud identity where relevant
- Async and cancellation behavior
- Connection pooling and timeout behavior
- Vendor and community support
- Available bulk/read APIs if high-volume profiling becomes necessary

Package versions should be tested with the actual database versions declared in the support matrix. A connector version that restores successfully is not enough to qualify a provider.

## Suggested Provider Order

### 1. SQL Server provider extraction

Keep SQL Server as the reference implementation, but move it behind interfaces. This establishes the compatibility baseline and reveals SQL Server assumptions in common services.

### 2. PostgreSQL

Recommended first new provider because it provides meaningful architectural proof without Oracle's more specialized connection and schema/service vocabulary. It should support:

- Database connection and schema selection
- Tables, views, columns, constraints, and foreign keys
- Common data type mapping
- Column profiling
- Explicit relationship reports
- Basic table DDL export where safe

### 3. IBM Db2 LUW

IBM Db2 is practical as a provider after PostgreSQL parity is stable. Start with Db2 LUW only:

- Use `Net.IBM.Data.Db2`, the IBM ADO.NET provider available for modern .NET.
- Support Windows, Linux, and other LUW deployments according to the provider's platform package and native dependencies.
- Begin with database/schema selection, catalog discovery, tables, views, columns, constraints, relationships, profiling, script export, and Excel reporting.
- Use Db2 catalog views such as `SYSCAT.TABLES`, `SYSCAT.COLUMNS`, and related constraint/routine views.
- Account for Db2 identifier rules, double-quoted identifiers, schemas, native data types, identity/generated columns, sequences, and Db2-specific DDL.
- Treat Db2 i and Db2 for z/OS as separate future targets rather than assuming catalog and connection behavior is identical.

A suitable first validation environment is IBM Db2 Community Edition on Windows or Docker. Community Edition is free and full-featured for small workloads, with IBM's 16 GB memory and 4-core limits.

### 4. Oracle Database

Implement after the Db2 LUW connection and schema model has been proven. Oracle should support:

- Host, port, service name, and authentication options
- Schema/user-oriented metadata discovery
- `ALL_*` and/or `USER_*` catalog views selected according to permissions
- Oracle-specific data types and generated/identity columns
- Oracle constraint and relationship discovery
- Profiling with provider-specific SQL

Oracle DDL export and package/procedure support should be scheduled separately from basic browsing and reporting if they substantially increase scope.

### 5. MySQL and MariaDB

These databases can share much of a MySQL-family implementation but should retain separate provider identities or capability profiles if version-specific behavior matters.

### 6. SQLite

SQLite is strategically useful as a lightweight provider for development and automated integration tests. Its operational model differs from server databases, so it should not drive server-oriented abstractions by itself.

### 7. Microsoft Access (.accdb and .mdb)

Microsoft Access can be added as a file-based provider for both modern `.accdb` and legacy `.mdb` databases on Windows. Treat this as a separate provider profile with explicit limits around platform support, single-file locking/concurrency behavior, and metadata completeness compared to server engines.

Access-specific considerations to plan for up front:

- Runtime dependency and platform: require a compatible ACE OLE DB provider (`Microsoft.ACE.OLEDB.12.0` or `16.0`) on Windows, with process/driver bitness alignment.
- Connection model: use file-path-first connection UX instead of server/port/database semantics; support both local and UNC/network paths.
- Authentication model: Access does not follow SQL Server/PostgreSQL-style authentication; account for database-password/workgroup variations and no-op credential fields where appropriate.
- Locking and concurrency: define read-only vs read-write behavior explicitly; document lock-file behavior (`.laccdb`/`.ldb`) and shared-file contention expectations.
- Metadata differences: Access has provider-unique object classes (Queries, Reports, Forms, Macros, Modules) that do not map 1:1 with server-database object taxonomies.
- Schema semantics: Access has no true server schema hierarchy; normalize owner/schema display carefully to avoid SQL Server assumptions.
- SQL and type behavior: Access SQL dialect, functions, date/time literals, and type names differ substantially from T-SQL/PostgreSQL/MySQL/Db2.
- Script/export expectations: full procedural/native DDL export is more limited; capability gating must clearly explain unsupported script scenarios.
- Provider-specific object support policy: treat Access Reports as an Access-only object class rather than forcing it into cross-provider “views/routines” buckets.
- Operational constraints: include file permissions, path validation, long-path behavior, and temporary-file handling in deployment guidance.

Recommended Access rollout sequence:

1. Access Phase A - connection baseline
   - Validate `.accdb` and `.mdb` connection/open behavior, bitness compatibility, and clear error messaging when ACE is missing.
   - Add file-path connection UX and minimal validation before any discovery work.
2. Access Phase B - common metadata baseline
   - Implement table/column discovery, row counts, core profiling, and explicit relationship discovery where metadata is available.
   - Keep non-portable object classes gated while preserving consistent UI messaging.
3. Access Phase C - Access-specific object exploration
   - Add optional Access Objects surface for Queries/Reports/Forms/Macros/Modules.
   - Decide per object class: browsable metadata only, exportable definition, or unsupported.
4. Access Phase D - reporting and hardening
   - Confirm table/relationship report generation parity for supported Access metadata.
   - Add locking/performance guidance for large files and shared usage patterns.

## Phased Delivery Plan

### Planning principle

The first implementation slice is intentionally SQL Server-only. The goal of the first phases is not to add PostgreSQL support; it is to prove that the existing SQL Server workflows can pass through provider-neutral interfaces without behavior changes. PostgreSQL begins only after that abstraction and its baseline regression tests pass.

### Phase 0: Baseline and acceptance criteria

- Record current SQL Server workflows and expected outputs.
- Add a test project with solution discovery and CI-compatible execution.
- Identify the metadata and profiling permissions currently required.
- Add baseline tests for connection, database enumeration, table and column discovery, relationship discovery, profiling, relationship reports, and exports.
- Record performance baselines for representative table sizes.
- Inventory every direct use of `Microsoft.Data.SqlClient`, SQL Server catalog views, T-SQL, and SQL Server terminology in view models.

Exit criteria: existing SQL Server behavior is repeatable, measured, and protected by regression tests before provider refactoring begins.

### Phase 1: Extract one SQL Server workflow

- Introduce only the provider-neutral interfaces needed for connection validation and table/column discovery.
- Define a small provider type and capability model without attempting to model every future provider feature.
- Move connection-string construction and database/table/column discovery out of session state and Razor Pages.
- Move direct `SqlConnection` and `SqlCommand` usage for that narrow workflow into a SQL Server provider implementation.
- Register providers and provider resolution through dependency injection.
- Keep SQL Server as the default provider and preserve existing pages, routes, and data shapes.
- Add unit tests around connection options, identifier escaping, metadata mapping, and capability selection.

Exit criteria: connect, enumerate databases, and discover tables and columns work through the provider boundary; the baseline tests pass; and Razor Pages no longer create SQL Server connections for this workflow.

Do not add PostgreSQL in this phase. Profiling, scripts, DDL, and additional provider-aware UI can remain SQL Server-specific until the narrow boundary is proven.

### Phase 2: Complete provider extraction

- Extract profiling and remaining catalog/script operations only after the discovery boundary is stable.
- Move connection-string construction and direct SQL Server types out of the session model and application services completely.
- Preserve existing pages, report formats, and routes through provider-neutral orchestration.
- Move SQL Server catalog queries and T-SQL generation into provider components.
- Add provider capability descriptors and provider resolution.
- Add unit and regression tests around escaping, metadata mapping, profiling, scripts, and capability selection.

Exit criteria: all existing SQL Server workflows operate through provider interfaces without behavior regression, and Razor Pages and reporting services do not depend on `Microsoft.Data.SqlClient` types.

### Phase 3: Provider-aware connection UX and common metadata

- Add database provider selection to the connection page.
- Render fields based on provider capabilities.
- Validate required provider settings before attempting a connection.
- Add provider-specific error translation and troubleshooting messages.
- Define a credential-retention strategy for the deployment environment.
- Ensure secrets are not written to logs, exported manifests, reports, or diagnostics.
- Include provider, host, database/schema, and connection failure category in safe diagnostics where appropriate.
- Normalize table, column, relationship, type, and routine metadata.
- Update reports to use normalized fields plus native metadata.
- Preserve provider details in generated Excel and ERD metadata where useful.
- Make capability-driven UI decisions for unsupported object classes and exports.
- Verify existing SQL Server report layouts remain stable or intentionally versioned.

Exit criteria: a provider can be selected and validated through one consistent connection workflow, common models contain no provider-specific SQL assumptions, and reporting contains no provider-specific SQL.

### Phase 4: PostgreSQL proof provider

- Add the Npgsql dependency and PostgreSQL provider implementation.
- Support connection, database/schema enumeration, table and column discovery, relationship discovery, and basic profiling.
- Add provider-specific mapping for PostgreSQL data types, arrays, JSON, UUID, generated columns, and sequences/identity behavior.
- Test quoted identifiers, mixed-case identifiers, schemas, nullability, defaults, and large tables.
- Add integration tests using a controlled PostgreSQL test instance or container in CI.

Exit criteria: a user can connect to PostgreSQL, browse schema information, profile selected tables, and generate the supported reports without changing common services.

### Phase 5: IBM Db2 LUW provider

- Add and isolate `Net.IBM.Data.Db2` and the required platform package.
- Start with Db2 LUW; do not infer Db2 i or Db2 for z/OS support.
- Discover databases and schemas using Db2 catalog views and the deployment's privilege model.
- Map Db2 native types, identity/generated columns, sequences, constraints, routines, and views.
- Implement provider-specific quoting, profiling, relationship discovery, and native/reconstructed DDL export.
- Add integration tests against Db2 Community Edition or a controlled Db2 LUW instance.

Exit criteria: supported Db2 LUW workflows meet the same SQL Server/PostgreSQL product-level contract and use provider-specific metadata and SQL correctly.

### Phase 6: Oracle provider

- Add and isolate the Oracle managed connector.
- Define service-name, SID, and schema connection options only if all are intentionally supported.
- Discover accessible tables and metadata through Oracle dictionary views compatible with the intended privilege model.
- Map Oracle native and vendor types, including date/time, number, character, LOB, JSON, and object-type scenarios as scoped.
- Implement provider-specific sampling and profiling behavior.
- Add integration tests with a supported Oracle version and least-privilege test account.

Exit criteria: supported Oracle workflows meet the same product-level contract as SQL Server and PostgreSQL.

### Phase 7: Additional providers and hardening

- Add MySQL/MariaDB if product demand justifies the maintenance burden.
- Add SQLite for local demonstrations and lightweight tests if useful.
- Add Microsoft Access support for both `.accdb` and `.mdb` files when a Windows deployment profile and ACE dependency policy are defined.
- Evaluate ODBC only for explicitly requested database products and versions.
- Add provider conformance reports and a support matrix.
- Conduct performance, cancellation, permission, connection-failure, and security hardening across providers.

Exit criteria: each supported provider has a documented support matrix, tested versions, required privileges, known limitations, and operational guidance.

## Feature Prioritization

Use feature tiers so support does not stall behind one difficult capability.

### Tier 1: Core reporting foundation

- Connect and validate
- Discover accessible schemas, tables, and columns
- Enumerate row counts where available
- Discover explicit relationships
- Profile common data types
- Generate table and relationship Excel reports

### Tier 2: Expanded exploration

- Views
- Basic routines
- Object scripts
- Table DDL reconstruction or native DDL retrieval
- Value-frequency analysis
- Suggested relationships
- ERD generation

### Tier 3: Provider-specific features

- Database packages and custom types
- Advanced partition and statistics metadata
- Specialized spatial or vendor data types
- Native optimized profiling procedures
- Full procedural object scripting
- Cross-schema deployment exports
- Access-specific object classes (Queries, Reports, Forms, Macros, Modules)

A provider can be released at Tier 1 while Tier 2 and Tier 3 remain documented as unsupported.

## Testing Strategy

### Unit tests

- Connection option validation
- Connection-string construction without secret leakage
- Identifier quoting
- Type normalization
- Capability-based feature selection
- Metadata mapping
- Relationship inference
- DDL generation for representative objects

### Provider contract tests

Define a shared test suite run against each provider implementation. Each provider runs all applicable tests and explicitly skips only tests excluded by its declared capabilities.

### Integration tests

Use controlled SQL Server, PostgreSQL, Oracle, and any later provider test instances. Include:

- Multiple schemas
- Mixed-case and quoted identifiers
- Keys and indexes
- Views and routines
- All major supported data type categories
- Empty and large tables
- Nullable/default/generated columns
- Restricted-permission users
- TLS and invalid-certificate scenarios where supported

### Report and golden-file tests

Verify stable semantic results rather than brittle binary workbook bytes. Check workbook sheet names, row values, hyperlinks, relationship content, ERD content, and script package manifests.

### Performance tests

Measure discovery and profiling on representative tables. Require cancellation, query timeouts, and bounded memory usage. Do not make metadata queries or value-frequency analysis unbounded by default.

## Security and Operational Considerations

- Use parameterized provider APIs for all values.
- Quote identifiers according to each provider's grammar.
- Reject unsupported or malformed provider options early.
- Require explicit opt-in for untrusted TLS certificates.
- Prefer least-privilege, read-only profiling accounts.
- Never deploy optional profiling procedures automatically.
- Define query timeouts and concurrency limits per provider.
- Protect credentials in session state and logs; plan an external secret store if the application moves beyond local use.
- Provide clear privilege documentation for metadata, profiling, and optional script retrieval.
- Account for data residency and sensitive sample values in frequency distributions and reports.

## Performance Strategy

Database profiling can become expensive. Apply these safeguards consistently:

- Per-query and per-job cancellation
- Configurable command timeouts
- Provider-specific concurrency and batch limits
- Optional sampling for very large tables
- Metadata-only mode for discovery
- Explicit opt-in for value-frequency analysis
- Streaming readers where possible
- Guardrails for high-cardinality or large-text columns
- Observable query duration and row/column counts without logging values

SQL Server's optional optimized stored procedure should remain a SQL Server capability. Other providers may later get their own optimized profiling mechanism, but the common API should not assume it exists.

## Support and Compatibility Matrix

Before releasing a provider, document:

- Database engine and tested versions
- Connector package and version
- Supported authentication modes
- Supported TLS modes
- Required privileges
- Supported discovery features
- Supported profiling/statistical operations
- Supported report types
- DDL/script limitations
- Identifier and schema rules
- Known differences from SQL Server
- Maximum tested scale

Do not claim general provider support only because a connector can open a socket. Support should be defined by tested application features.

## Risks and Mitigations

| Risk | Mitigation |
| --- | --- |
| SQL Server assumptions remain in common models or pages | Extract SQL Server first and enforce provider-neutral references through interfaces and tests |
| Providers differ too much for one interface | Use focused interfaces and declared capabilities rather than a monolithic provider contract |
| Connector availability changes or has licensing concerns | Review licensing, maintenance, and .NET support before adoption; isolate dependencies behind providers |
| DDL cannot be reproduced reliably | Distinguish native DDL, reconstructed DDL, and unsupported export; do not promise round-trip fidelity |
| Profiling becomes expensive or unsafe | Add timeouts, cancellation, sampling, concurrency limits, and explicit frequency-analysis controls |
| Permissions vary significantly | Support least-privilege discovery where possible and publish provider-specific permission requirements |
| Provider-specific errors reach the UI inconsistently | Add a common operational error model while retaining safe diagnostic details |
| Credentials are exposed in diagnostics or session persistence | Centralize secret handling and add tests that scan logs and outputs for credential leakage |

## Proposed Milestone Deliverables

1. A baseline regression suite and SQL Server acceptance fixture set.
2. A narrow SQL Server discovery provider with provider interfaces and DI resolution.
3. Complete SQL Server provider extraction with baseline behavior preserved.
4. Provider capability and terminology design, provider-aware connection model, and secure credential handling.
5. Provider-neutral metadata/reporting pipeline without provider-specific SQL in common services.
6. PostgreSQL Tier 1 release only after the abstraction gate passes.
7. Oracle Tier 1 spike and permission catalog.
8. Oracle Tier 1 release if the spike meets product constraints.
9. Public provider support matrix and operator guide.

## Decision Gates

### Gate 1: Abstraction proof

Proceed only after a baseline test project exists and SQL Server is operating through the proposed interfaces without behavior regression. The minimum passing proof is connect, database enumeration, table discovery, column discovery, relationship discovery, and the existing report/profile behavior for the covered regression fixtures.

### Gate 2: PostgreSQL proof

Proceed to Oracle only after PostgreSQL demonstrates that the common metadata, profiling, reporting, and connection workflows do not require database-specific branches in Razor Pages or report services.

### Gate 3: Oracle feasibility

Confirm supported Oracle deployment modes, authentication, connector licensing, required privileges, dictionary views, tested versions, and whether package/routine scripting is part of the first release.

### Gate 4: Expansion

Add another provider only when there is a documented business need and a named support owner. Each provider adds testing, documentation, security review, and long-term maintenance obligations.

## Provider Priority & Implementation Feasibility Assessment

This section provides an analysis of database providers currently implemented, not yet implemented, and strategic priorities for future expansion (as of December 2024).

### Currently Implemented Providers (6 Active)

All providers are fully implemented and support core features:

| Provider | Status | Notes |
|----------|--------|-------|
| **SQL Server** | ✅ Fully supported | OLTP database, enterprise standard, Windows/.NET ecosystem integration |
| **PostgreSQL** | ✅ Fully supported | OLTP database, open-source, enterprise adoption, cloud-native |
| **Oracle Database** | ✅ Fully supported | OLTP database, legacy enterprise systems, mission-critical deployments |
| **MySQL** | ✅ Fully supported | OLTP database, web applications, startups, cloud services (AWS RDS, Azure MySQL) |
| **IBM Db2** | ✅ Fully supported | OLTP database, banking & financial sector, mainframe integration |
| **Microsoft Access** | ✅ Fully supported | File-based OLTP, legacy business applications, desktop databases |

**Feature Support by Provider:**

All six implemented providers support: Database Listing, Schema Discovery, Table/Column Discovery, Object Browser, Script Browser, Table Profiling, Constraints, Relationships, ERD Diagram, Script Export, and Reports.

### Defined but Not Yet Implemented Providers (1)

| Provider | Status | Reason | Effort |
|----------|--------|--------|--------|
| **SQLite** | 🔴 Not implemented | File-based, single-connection model; different architecture from server databases | Low |

**SQLite Assessment:**
- Enum defined in `DatabaseProviderType.cs`
- Placeholder `NotYetImplementedMetadataProvider` registered in `Program.cs`
- All features return `false` in `DatabaseProviderCapabilities.Supports()`
- **NuGet Package:** `Microsoft.Data.Sqlite` (available)
- **Use Cases:** Embedded systems, mobile apps, development/testing, single-file databases
- **Implementation Path:** Straightforward once architectural patterns are established; minimal server connection overhead
- **Testing:** Can create `.db` files locally; no server setup required

### Not Yet Defined: Potential Future Providers

#### High Business Impact (Cloud Analytics)

| Database | Category | Key Characteristics | NuGet | Testing Cost | Priority |
|----------|----------|---------------------|-------|--------------|----------|
| **Snowflake** | OLAP Warehouse | Cloud-only, separates compute/storage, pay-per-query, explosive adoption (2021-2024) | `Snowflake.Data` | 💰 $4-10/hr | ⭐⭐⭐⭐ |
| **Google BigQuery** | OLAP Warehouse | Google Cloud analytics, $300 trial credit, 1TB/mo free queries | ODBC/JDBC | 💰 $0-10/mo | ⭐⭐⭐⭐ |
| **AWS Redshift** | OLAP Warehouse | AWS data warehouse, $1-5/hr, 2-mo free tier | ODBC/JDBC | 💰 $1-5/hr | ⭐⭐⭐ |

#### Medium Effort, Low Cost

| Database | Category | Key Characteristics | NuGet | Testing Cost | Priority |
|----------|----------|---------------------|-------|--------------|----------|
| **MariaDB** | OLTP (MySQL variant) | Open-source MySQL alternative, shares 90% of MySQL logic | Reuse MySQL drivers | FREE (Docker) | ⭐⭐ |
| **Azure SQL Server** | OLTP | Managed SQL Server in Azure, can reuse SQL Server provider mostly | `Microsoft.Data.SqlClient` | FREE (Trial) | ⭐⭐ |

#### Specialized/Enterprise (Niche)

| Database | Category | Use Case | NuGet | Testing Cost | Priority |
|----------|----------|----------|-------|--------------|----------|
| **SAP HANA** | OLAP/OLTP Hybrid | Enterprise data warehouse | SAP HANA client .NET provider | 💰 License req'd | ⭐ |
| **CockroachDB** | Distributed OLTP | PostgreSQL-compatible, distributed SQL | Reuse PostgreSQL drivers | FREE (Docker) | ⭐ |
| **Cassandra** | NoSQL (Column) | Distributed, high-scale time-series | Cassandra .NET driver | 💰 Cluster setup | ❌ |
| **MongoDB** | NoSQL (Document) | JSON documents, flexible schema | MongoDB .NET driver | FREE (Docker) | ❌ |

### OLAP vs. OLTP: Architectural Implications

**Key Distinction:**

**OLTP (Online Transaction Processing)** — What is currently implemented:
- Purpose: Real-time transactional operations
- Query Pattern: Many small, fast queries (insert/update/delete)
- Data Size: Moderate (GBs to low TBs)
- Current Providers: SQL Server, PostgreSQL, Oracle, MySQL, Db2, Access
- Use Case: "Process a customer order RIGHT NOW"
- Optimization: Row-based, normalized schemas, ACID compliance, indexes

**OLAP (Online Analytical Processing)** — What Snowflake/BigQuery represent:
- Purpose: Business intelligence & analytics
- Query Pattern: Few, large, complex queries (scans millions of rows)
- Data Size: Massive (TBs to PBs)
- Potential Providers: Snowflake, BigQuery, Redshift, Synapse
- Use Case: "Show me sales trends across all 5 years of data"
- Optimization: Column-based storage, denormalized schemas, query speed over ACID

**Impact on Database Profiler:**
- OLAP warehouses use different metadata models than OLTP databases
- Schema discovery, constraint tracking, table profiling may require different queries
- Relationship inference and ERD generation work differently (denormalized fact/dimension tables vs. normalized schemas)
- Profiling queries (row counts, data distributions) remain valid but performance profiles differ
- UI may need warehouse-specific terminology (fact tables, dimensions, measures vs. schemas, tables, columns)

**Recommendation:** OLAP support should be a separate strategic initiative with dedicated design; do not force OLAP providers into OLTP workflows.

### Test Database Accessibility & Setup Cost

This is the **primary blocker** for adding new provider support. Assessment of practical testing feasibility:

#### Easy/Free Setup ✅

| Database | Setup Effort | Cost | Test Instance | Time to Ready | Notes |
|----------|---|---|---|---|---|
| **SQLite** | ⭐ Trivial | FREE | Create a `.db` file | < 1 minute | No server needed |
| **PostgreSQL** | ⭐ Easy | FREE | Local install or Docker | 5-10 minutes | `docker run --name postgres ...` |
| **MySQL** | ⭐ Easy | FREE | Local install or Docker | 5-10 minutes | `docker run --name mysql ...` |
| **MariaDB** | ⭐ Easy | FREE | Docker | 5-10 minutes | Drop-in MySQL alternative |
| **CockroachDB** | ⭐ Easy | FREE | Docker or local binary | 10-15 minutes | PostgreSQL-compatible |

#### Moderate Effort / Low Cost

| Database | Setup Effort | Cost | Test Instance | Time to Ready | Notes |
|----------|---|---|---|---|---|
| **SQL Server 2022** | ⭐⭐ Moderate | FREE | Docker (Linux container) | 10-15 minutes | Connection string requires adjustment |
| **Oracle Express 21c** | ⭐⭐ Moderate | FREE | Docker or local installer | 15-20 minutes | Limited to 12GB, good for dev/test |
| **IBM Db2 Community** | ⭐⭐ Moderate | FREE | Docker Community Edition | 20-30 minutes | Good for testing |

#### Difficult / Requires Cloud Account & Potential Costs 🚫

| Database | Setup Effort | Cost | Test Instance | Time to Ready | Barrier |
|----------|---|---|---|---|---|
| **Snowflake** | ⭐⭐⭐⭐ Hard | 💰 $4-10/hr | Cloud sign-up + account | 20-30 minutes | Credit card required; free $400 trial |
| **Google BigQuery** | ⭐⭐⭐⭐ Hard | 💰 $0-10/mo | Google Cloud sign-up | 20-30 minutes | Credit card required; free $300 trial, 1TB/mo queries |
| **AWS Redshift** | ⭐⭐⭐⭐ Hard | 💰 $1-5/hr | AWS sign-up + cluster provision | 30-60 minutes | Credit card required; 2-mo free tier |

### Strategic Recommendations for Next Provider

**Rank by impact + feasibility:**

1. **SQLite** (Easiest)
   - **Effort:** Very low; existing enum and placeholder infrastructure
   - **Cost:** Free; no testing setup needed
   - **Business Value:** Medium (embedded systems, development testing)
   - **Action:** Implement after PostgreSQL/Oracle stability proven; use as development/test fixture

2. **Snowflake** (Highest Business Value)
   - **Effort:** High; different architectural model (OLAP warehouse)
   - **Cost:** $4-10/hr on trial credit; can burn through $400 credit quickly with large datasets
   - **Business Value:** Very high (explosive cloud adoption, modern data stacks)
   - **Action:** Schedule as separate multi-week initiative; design warehouse-specific UI/metadata handling; requires business stakeholder buy-in

3. **BigQuery** (High Value, Google Ecosystem)
   - **Effort:** High; different architectural model (OLAP warehouse)
   - **Cost:** $0-10/mo on trial; more cost-predictable than Snowflake
   - **Business Value:** High (Google Cloud integration, analytics)
   - **Action:** Similar to Snowflake; consider as paired implementation or secondary OLAP option

4. **MariaDB** (Low Effort, Low Cost)
   - **Effort:** Very low; reuse 90% of MySQL provider logic
   - **Cost:** Free (Docker)
   - **Business Value:** Medium (MySQL ecosystem choice)
   - **Action:** Implement as quick win once MySQL provider stabilizes

5. **Azure SQL Server** (Managed SQL Server)
   - **Effort:** Very low; largely reuse SQL Server provider with Azure-specific connection options
   - **Cost:** Free trial ($300 credit)
   - **Business Value:** Medium (Azure ecosystem, managed database)
   - **Action:** Implement as SQL Server variant after base SQL Server provider matures

### Decision Criteria for Adding New Providers

Before implementing a new provider, evaluate:

1. **Business Need:** Is there documented customer demand or strategic initiative driving this?
2. **Testing Feasibility:** Can a test database be provisioned easily without ongoing costs?
3. **Implementation Fit:** Does the provider's architecture align with OLTP/OLAP model DatabaseProfiler currently supports?
4. **Maintenance Burden:** What is the long-term cost of supporting this provider across versions and features?
5. **NuGet Ecosystem:** Is there a stable, maintained ADO.NET connector available?

### Implementation Roadmap (Proposed)

| Phase | Timeline | Providers | Key Deliverables |
|-------|----------|-----------|------------------|
| **Phase 1 (Current)** | Now | SQL Server, PostgreSQL, Oracle, MySQL, Db2, Access | Multi-database abstraction, provider interfaces, test coverage |
| **Phase 2 (Future)** | Q1 2025 | SQLite (optional) | Lightweight provider, development/test fixtures |
| **Phase 3 (Strategic)** | Q2-Q3 2025 | Snowflake (requires decision) | Warehouse-specific UI, OLAP metadata model, analytics workflows |
| **Phase 4 (Opportunistic)** | 2025+ | MariaDB, BigQuery, CockroachDB (if demand warrants) | Low-effort wins; niche ecosystem expansion |

## Recommended Immediate Next Steps

1. Add a test project and solution wiring, and establish baseline tests for SQL Server connect, database enumeration, table/column discovery, profiling, relationships, and exports.
2. Inventory every direct use of `Microsoft.Data.SqlClient`, SQL Server catalog views, T-SQL, and hidden SQL Server terminology in view models.
3. Record required permissions and performance baselines for representative SQL Server fixtures.
4. Design the smallest provider-neutral interfaces and capability flags needed for connection and table/column discovery.
5. Move connection-string creation and database/table/column discovery behind a SQL Server provider implementation with DI resolution.
6. Run the baseline suite and Gate 1 checks before broad extraction or PostgreSQL work.
7. Add PostgreSQL table and column discovery only after the first SQL Server workflow has passed through the provider boundary without regression.

## Appendix A: Delivery Control Notes

This appendix defines concise planning controls to keep multi-database delivery predictable and auditable across phases.

### A1. Per-provider capability matrix (living artifact)

Maintain a matrix per provider and keep it current in source control. Use these statuses:

- Supported
- Partially supported
- Not supported
- Planned

Track at least these capabilities:

- Connect and validate
- List databases or services
- List schemas
- Table and column discovery
- Relationship discovery (explicit)
- Relationship suggestions
- Table profiling (core stats)
- Frequency analysis
- View discovery
- Routine discovery (procedures/functions/packages)
- Object script retrieval
- Table DDL export
- ERD export
- Excel table report
- Excel relationship report
- File-based source selection and locking mode (read-only/read-write), where applicable
- Provider-unique object classes (for Access: Queries, Reports, Forms, Macros, Modules)

### A2. Definition of done by provider

A provider is release-ready only when all required checks pass:

1. Contract tests pass for all declared capabilities.
2. Integration tests pass against declared database versions.
3. Performance baseline captured (discovery and profiling).
4. Security checks completed (secrets, TLS behavior, least privilege).
5. Capability matrix and support matrix updated.
6. Known limitations and workarounds documented.
7. No regression in existing SQL Server workflows.

### A3. Known limitations log

Maintain a provider-specific limitations table with:

- Limitation ID
- Provider
- Affected feature
- Impact (User-facing behavior)
- Workaround
- Severity
- Planned phase/fix target
- Owner
- Last review date

Do not ship hidden gaps. Any unsupported behavior must either be disabled in the UI with explanation or fail fast with a clear message.

Backlog note: Add a Median statistic for date/time profiling in a future phase.

### A4. Version and tested-environment matrix

Record and keep current for each provider:

- Database engine and exact tested versions
- Connector package and exact version
- .NET SDK/runtime used for testing
- OS/platform used for validation
- Authentication modes tested
- TLS modes tested
- Required privileges validated

Treat this matrix as a release artifact, not optional notes.

### A5. Phase risk and rollback notes

For each phase, document:

- Primary risks
- Triggers/indicators of failure
- Rollback approach
- Data or configuration migrations involved
- Owner and decision gate

Rollback should prefer feature flags or provider-level disablement over emergency code removal.

### A6. Limited Access Validation Plan

If maintainers cannot directly access all target database engines, use a staged validation model that still produces trustworthy release evidence.

#### A6.1 Validation tiers

- Tier 1 (Maintainer-owned): SQL Server baseline plus one additional provider (recommended: PostgreSQL).
- Tier 2 (Team-partner-owned): Oracle/MySQL/MariaDB/Microsoft Access (.accdb/.mdb)/other providers validated by internal partner teams who already operate those platforms.
- Tier 3 (Deferred): Providers with no current owner remain "planned" and are not treated as production-ready.

#### A6.2 Minimum evidence package per provider

A provider should not move to "supported" without all of the following:

1. Completed capability matrix row set.
2. Tested-environment entry (database version, connector version, OS, auth mode, TLS mode).
3. Contract test results for declared capabilities.
4. Integration run evidence for discovery, profiling, and report generation.
5. Known limitations and explicit unsupported features.
6. Named technical owner and review date.

#### A6.3 Team pilot workflow

1. Select one partner team with an existing environment for the target database.
2. Provide a scripted pilot checklist (connect, browse objects, profile table, generate reports, validate exports).
3. Run the checklist using least-privilege credentials.
4. Capture defects and limitations in the limitations log and capability matrix.
5. Triage into: block release, release with limitation, or backlog.
6. Re-run the pilot checklist after fixes before marking the provider as supported.

#### A6.4 Release gating with limited direct access

- No provider is "supported" based only on successful package restore or local compilation.
- If evidence is partial, mark the provider "preview" or "partner-validated" with explicit scope.
- The support matrix must clearly distinguish maintainer-validated vs partner-validated coverage.
- A provider without a named owner or recent validation date should be automatically downgraded to non-supported status.

#### A6.5 Practical first sequence

1. Establish the SQL Server regression baseline and test-project wiring.
2. Extract and prove connection plus table/column discovery behind the SQL Server provider boundary.
3. Complete SQL Server provider extraction and pass Gate 1 without behavior regression.
4. Add the provider-aware connection model and normalize the reporting pipeline.
5. Pass Gate 2 and deliver PostgreSQL Tier 1 from maintainer-owned testing.
6. Run Oracle, MySQL, and Microsoft Access (.accdb/.mdb) pilot validations with partner teams.
7. Promote each provider only after the evidence package is complete.

This approach allows progress without waiting for full database-lab access while preserving reliability and transparency.

### A6.6 PostgreSQL Phase 2 manual verification checklist

Use this checklist for the current PostgreSQL slice (connect, database listing, object browser, and column browser).

1. Connection page
   - Select **Database type = PostgreSQL**.
   - Verify **Windows trusted authentication pass-through** is disabled.
   - Verify the mode note explains PostgreSQL currently supports user name/password authentication.

2. Connect with valid PostgreSQL credentials
   - Enter `host` or `host:port`, plus user name and password.
   - Click **Connect**.
   - Expected result: navigation to **Databases** page with a captured-connection status message.

3. Database listing
   - Verify user databases are listed (templates excluded).
   - Expected result: status text reports discovered database count.

4. Object browser
   - Select a database and click **View Objects**.
   - Verify counts/lists populate for tables, views, functions, and stored procedures.
   - Verify unsupported flows (scripts, profiling, reports, relationships, ERD) remain gated with explicit provider-aware messaging.

5. Column browser
   - Open a table from **Object Browser**.
   - Verify columns load with ordinal, type, length, nullability, PK/index/FK indicators, and sortable headers.

6. Negative checks
   - Attempt submission without credentials for PostgreSQL.
   - Expected result: connection does not proceed.
   - Attempt forced Windows-auth selection (if posted manually).
   - Expected result: server-side validation error that PostgreSQL supports user name/password only.

7. Regression checks
   - Repeat the SQL Server happy path (connect → database list → object browser → column browser).
   - Expected result: no behavior regression versus Phase 1 baseline.

## Conclusion

Multi-database support is practical and can significantly broaden the usefulness of Database Profiler. 
The key is to treat database connectivity, metadata discovery, type mapping, profiling SQL, and DDL generation
as provider-specific capabilities while retaining the existing UI, common models, reports, and orchestration. 
A staged SQL Server-to-PostgreSQL-to-Oracle path provides the best balance between proving the architecture and limiting operational risk.

## Appendix : Future Work Possibilities
Group 1 — Complete the mainstream database landscape
- SQLite
- MongoDB
- MariaDB
Group 2 — Enterprise cloud data platforms
- Snowflake
- Amazon Redshift
- Google BigQuery
- Amazon DynamoDB
Group 3 — Specialized database technologies
- Redis
- Elasticsearch
- DuckDB
- Cassandra
One architectural consideration
MongoDB, Redis, Elasticsearch, and DynamoDB aren't conventional relational databases.