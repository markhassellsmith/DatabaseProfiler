# Database Profiler

A web app for exploring database schemas, profiling table data, and generating documentation and reports—without writing queries.

## Features

- [Connect to multiple database engines](#database-connections)
- [Browse schemas, objects, and definitions](#schema-and-object-exploration)
- [Profile table data](#data-profiling)
- [Explore relationships and constraints](#relationships-and-constraints)
- [Create and export visual ERDs](#entity-relationship-diagrams)
- [Generate reports and script packages](#reports-and-exports)
- [Render migration scripts for a target dialect](#script-migration-assistance)
- [Personalize the application](#preferences)

## Database connections

Connect to SQL Server, PostgreSQL, Oracle, MySQL, IBM Db2, Microsoft Access, or SQLite. Save connection profiles for reuse. Feature availability varies by database provider.

![Connection screen showing database providers](Docs/screenshots/feature-providerconnections.png)
![Connection screen showing saved connection profiles](Docs/screenshots/feature-savedconnections.png)


## Schema and object exploration

Browse databases and schemas, inspect tables and columns, and see available views, functions, stored procedure definitions, and triggers. Trigger presentation is scope-aware where supported (object-level, database-level, and server-level) so provider-specific trigger models are shown clearly in the Object Browser. Schema filters help focus on selected areas of a database.
![Object browser for selecting tables, views, functions, stored procs, etc.](Docs/screenshots/feature-object-browser.png)

From the Object Browser, select any table to open the Column Browser and inspect column definitions, data types, and key metadata.
![Column browser for viewing columns, data types, keys.](Docs/screenshots/feature-column-browser.png)


## Data profiling

By clicking on Data Profile on the top menu, you can analyze row counts, null and distinct values, numeric and date ranges, text lengths, and common-value frequencies. Profiling settings let you control sampling and execution limits.

![Table profiling results](Docs/screenshots/feature-data-profile.png)

## Relationships and constraints

Review the declared foreign keys alongside suggested relationships inferred from metadata. Inspect keys, unique and check constraints, and export relationship or constraint summaries.

![Relationship and constraint browsers](Docs/screenshots/feature-relationships.png)

## Entity-relationship diagrams

Choose tables and relationship types to build an interactive ERD. Arrange and save layouts, add annotations, then print or export the diagram as SVG or PNG. ERD data can also be exported as SQL DDL or Mermaid.

![Interactive ERD with diagram controls](Docs/screenshots/feature-erd.png)

## Reports and exports

Create Excel reports for tables, relationships, and constraints, or package selected object scripts in a ZIP file. Long-running table reports run in the background with progress tracking.

Script packages include one file per selected object (including triggers), a combined script, a manifest, and a migration review report. Trigger selections from supported providers are exported as non-empty trigger script files under the ZIP package and included in combined output ordering. Source and target dialects are identified in the generated output.

![Report selection and generated Excel workbook](Docs/screenshots/feature-reports.png)

## Script migration assistance

Choose a script target independently of the connected source provider: the current provider, ANSI SQL (SQL-92 subset), SQL Server, PostgreSQL, Oracle, MySQL, IBM Db2, Microsoft Access, or SQLite. Script target can be set globally in Settings and overridden for an individual ZIP export.

Common table DDL is rendered for the selected target, including provider-aware identifier quoting, common data types, and identity syntax. Simple view definitions receive conservative translation for wrappers, quoting, selected common functions, simple casts, and recognized pagination forms. Script Browser provides a source/target migration preview, migration-review notes, a platform adaptation guide, and copy-with-comments support.

Cross-provider procedural code and unsupported vendor-specific expressions are preserved rather than presented as a completed conversion. Views, procedures, functions, triggers, Access objects, defaults, computed expressions, rare types, and similar constructs may carry `PARTIAL TRANSLATION` or `TRANSLATION REQUIRED` notices for manual review. Each ZIP also includes `MIGRATION-REVIEW.txt` so translated and manual-review items can be reviewed before execution in a non-production target environment.

See [Script Generation Modes](Docs/SCRIPT_GENERATION_MODES.md) for scope, supported mappings, limitations, and resolved design decisions.

## Preferences

Choose from four themes, select the default script target dialect, and adjust report and export settings to suit your workflow.

![Settings and Thems](Docs/screenshots/settings-themes.png)

## Run locally

Requires the .NET 10 SDK and access to a supported database.

```bash
git clone https://github.com/markhassellsmith/DatabaseProfiler.git
cd DatabaseProfiler
dotnet run --project DatabaseProfiler.App/DatabaseProfiler.App.csproj
```

Open the local URL printed by `dotnet run`. Connections can be configured in the app; the optional SQL Server profiling procedure and deployment notes are in [Docs](Docs/).

## Publish a standalone Windows build

The `FolderProfile1` publish profile creates a self-contained Windows x64 application. It includes the .NET runtime, so the target computer does not need the .NET SDK or runtime installed.

```powershell
dotnet publish .\DatabaseProfiler.App\DatabaseProfiler.App.csproj -c Release -p:PublishProfile=FolderProfile1
```

The output is written to `DatabaseProfiler.App/bin/Release/net10.0/publish-desktop-standalone`. Run `LaunchDatabaseProfiler.cmd` from that folder; it starts the local web server and opens `http://localhost:5000` in the default browser. Keep the entire folder together because ASP.NET static assets and the native IBM Db2 client files cannot be bundled into the single executable.

## Documentation

- [Deployment guide](Docs/DEPLOYMENT_GUIDE.md)
- [SQL Server profiling procedure setup](Docs/QUICK_START_V3.md)
- [Multi-database architecture notes](Docs/MULTI_DATABASE_STRATEGY.md)
