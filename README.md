# Database Profiler

A web app for exploring database schemas, profiling table data, and generating documentation and reports—without writing queries.

## Features

- [Connect to multiple database engines](#database-connections)
- [Browse schemas, objects, and definitions](#schema-and-object-exploration)
- [Profile table data](#data-profiling)
- [Explore relationships and constraints](#relationships-and-constraints)
- [Create and export visual ERDs](#entity-relationship-diagrams)
- [Generate reports and script packages](#reports-and-exports)
- [Personalize the application](#preferences)

## Database connections

Connect to SQL Server, PostgreSQL, Oracle, MySQL, IBM Db2, or Microsoft Access. Save connection profiles for reuse. Feature availability varies by database provider.

![Connection screen showing database providers](DatabaseProfiler.App/Docs/screenshots/feature-providerconnections.png)
![Connection screen showing saved connection profiles](DatabaseProfiler.App/Docs/screenshots/feature-savedconnections.png)


## Schema and object exploration

Browse databases and schemas, inspect tables and columns, and see available views, functions, and stored procedure definitions. Schema filters help focus on selected areas of a database.
![Object browser for selecting tables, views, functions, stored procs, etc.](DatabaseProfiler.App/Docs/screenshots/feature-object-browser.png)

After clicking on the Production.Product table in the Object Browser's list of tables, we navigate to the Column browser to see the definitions, as shown below.
![Column browser for viewing columns, data types, keys.](DatabaseProfiler.App/Docs/screenshots/feature-column-browser.png)


## Data profiling

By clicking on Data Profile on the top menu, you can analyze row counts, null and distinct values, numeric and date ranges, text lengths, and common-value frequencies. Profiling settings let you control sampling and execution limits.

![Table profiling results](DatabaseProfiler.App/Docs/screenshots/feature-data-profile.png)

## Relationships and constraints

Review the declared foreign keys alongside suggested relationships inferred from metadata. Inspect keys, unique and check constraints, and export relationship or constraint summaries.

![Relationship and constraint browsers](DatabaseProfiler.App/Docs/screenshots/feature-relationships.png)

## Entity-relationship diagrams

Choose tables and relationship types to build an interactive ERD. Arrange and save layouts, add annotations, then print or export the diagram as SVG or PNG. ERD data can also be exported as SQL DDL or Mermaid.

![Interactive ERD with diagram controls](DatabaseProfiler.App/Docs/screenshots/feature-erd.png)

## Reports and exports

Create Excel reports for tables, relationships, and constraints, or package selected object scripts in a ZIP file. Long-running table reports run in the background with progress tracking.

![Report selection and generated Excel workbook](DatabaseProfiler.App/Docs/screenshots/feature-reports.png)

## Preferences

Choose from four themes and adjust report and export settings to suit your workflow.

![Settings and Thems](DatabaseProfiler.App/Docs/screenshots/settings-themes.png)

## Run locally

Requires the .NET 10 SDK and access to a supported database.

```bash
git clone https://github.com/markhassellsmith/DatabaseProfiler.git
cd DatabaseProfiler
dotnet run --project DatabaseProfiler.App/DatabaseProfiler.App.csproj
```

Open the local URL printed by `dotnet run`. Connections can be configured in the app; the optional SQL Server profiling procedure and deployment notes are in [Docs](Docs/).

## Documentation

- [Deployment guide](Docs/DEPLOYMENT_GUIDE.md)
- [SQL Server profiling procedure setup](Docs/QUICK_START_V3.md)
- [Multi-database architecture notes](Docs/MULTI_DATABASE_STRATEGY.md)
