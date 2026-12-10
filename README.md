# Database Profiler

For detailed documentation, features, and screenshots, please see [DatabaseProfiler.App/README.md](DatabaseProfiler.App/README.md).

A web app for exploring and profiling database schemas, generating documentation and reports, and assisting with migration-oriented script exports across supported database providers—without writing queries.

Script export supports a selected target dialect (current provider, ANSI SQL, or any supported provider), source/target migration preview, conservative table and simple-view translation, and explicit manual-review reports for vendor-specific or procedural code. See the [main feature guide](DatabaseProfiler.App/README.md#script-migration-assistance) for scope and limitations.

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
