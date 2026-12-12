# Database Profiler

For detailed documentation, features, and screenshots, please see [DatabaseProfiler.App/README.md](DatabaseProfiler.App/README.md).

A web app for exploring and profiling database schemas, generating documentation and reports, and assisting with migration-oriented script exports across supported database providers—without writing queries. This includes provider-aware trigger discovery, trigger presentation in object browsing, and trigger script packaging in Script Export ZIP output where supported.

Script export supports a selected target dialect (current provider, ANSI SQL, or any supported provider), source/target migration preview, conservative table and simple-view translation, and explicit manual-review reports for vendor-specific or procedural code. See the [main feature guide](DatabaseProfiler.App/README.md#script-migration-assistance) for scope and limitations.

## Release Highlights: Trigger Support

- Added trigger discovery and Object Browser presentation for SQL Server, PostgreSQL, Oracle, MySQL, IBM Db2, and SQLite.
- Added trigger script retrieval and Script Browser viewing where supported.
- Added trigger selection to Script Export ZIP packages, including individual trigger `.sql` files and combined script output.
- Added trigger migration-review comments and provider-specific translation guidance.
- SQLite trigger metadata remains limited to best-effort timing/event parsing.
- Microsoft Access is marked N/A because it does not expose database trigger objects.

## Quick Start

Requires the .NET 10 SDK and access to a supported database.

```bash
git clone https://github.com/markhassellsmith/DatabaseProfiler.git
cd DatabaseProfiler
dotnet run --project DatabaseProfiler.App/DatabaseProfiler.App.csproj
```

Open the local URL printed by `dotnet run`. Connections can be configured in the app; the optional SQL Server profiling procedure and deployment notes are in [DatabaseProfiler.App/Docs](DatabaseProfiler.App/Docs/).

## Documentation

- [Main README with features](DatabaseProfiler.App/README.md)
- [Deployment guide](DatabaseProfiler.App/Docs/DEPLOYMENT_GUIDE.md)
- [SQL Server profiling procedure setup](DatabaseProfiler.App/Docs/QUICK_START_V3.md)
- [Multi-database architecture notes](DatabaseProfiler.App/Docs/MULTI_DATABASE_STRATEGY.md)
