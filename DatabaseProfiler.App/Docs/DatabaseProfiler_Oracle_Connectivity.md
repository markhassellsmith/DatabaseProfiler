# DatabaseProfiler -- Oracle Database Connectivity Specification

## 1. Objective

Add Oracle Database support to the DatabaseProfiler ASP.NET Core Razor
Pages application.

The application should connect to Oracle databases using a native .NET
managed provider, consistent with the application's support for other
database platforms.

The implementation must NOT require installation of:

-   Oracle SQL Developer
-   Oracle Instant Client
-   Oracle Client software
-   Oracle database administration tools

The application should communicate directly with Oracle databases using
the managed .NET provider.

## 2. Required .NET Provider

Use Oracle's official managed .NET provider:

**NuGet package:** `Oracle.ManagedDataAccess.Core`

Install using Visual Studio Package Manager Console:

``` powershell
Install-Package Oracle.ManagedDataAccess.Core
```

The provider is managed code and does not require a separately installed
Oracle Client.

Namespace:

``` csharp
using Oracle.ManagedDataAccess.Client;
```

Official provider documentation:\
https://www.oracle.com/tools/technologies/quickstart-dotnet-for-oracle-database.html

## 3. Oracle Test Environment

The initial development and testing environment consists of:

  Property                Value
  ----------------------- ------------------------------
  Database product        Oracle AI Database Free 26ai
  Database version        23.26.4
  Operating system        Oracle Linux Server 10.3
  Virtualization          Oracle VirtualBox 7.2
  VM name                 Oracle Linux 10.3
  Linux hostname          oraclelinux
  Database name           FREE
  Database SID            FREE
  Pluggable database      FREEPDB1
  Listener port           1521
  Network configuration   VirtualBox NAT

The Oracle database has been successfully installed and configured.

The following services have been verified as running and registered with
the listener:

-   FREE
-   FREEXDB
-   FREEPDB1

The listener is listening on TCP port 1521.

## 4. Connection Information

The initial test connection uses:

  Property       Value
  -------------- ----------------------------------------
  Host           localhost
  Port           1521
  Service name   FREEPDB1
  Username       SYSTEM
  Password       Oracle database administrator password
  Protocol       TCP

The connection string uses Oracle Easy Connect syntax:

``` text
User Id=SYSTEM;Password=your_password;Data Source=localhost:1521/FREEPDB1;
```

Important: The SYSTEM password is the password established during Oracle
database configuration. It is NOT the Linux `oracleadmin` password.

For initial testing, SYSTEM may be used. For normal DatabaseProfiler
operation, create and use a dedicated Oracle database account with
appropriate metadata-reading permissions rather than using SYSTEM.

## 5. VirtualBox Networking

Oracle runs inside a Linux virtual machine, while DatabaseProfiler is
developed and initially executed on Windows 11.

The VirtualBox VM uses NAT networking.

A NAT port-forwarding rule has been configured:

  Host port   Guest port   Protocol
  ----------- ------------ ----------
  1521        1521         TCP

This makes the Oracle listener accessible from Windows through:

``` text
localhost:1521
```

The Windows TCP connection test succeeded using:

``` powershell
Test-NetConnection localhost -Port 1521
```

This confirms that the Windows host can establish a TCP connection to
the forwarded port.

However, an actual Oracle client connection has NOT yet been
successfully established.

SQL Developer currently returns:

``` text
ORA-17002: I/O Error
```

Therefore, the Oracle database installation and listener have been
verified, but successful application-level connectivity remains
unverified.

Do not assume that the Oracle connection works simply because the TCP
port is reachable.

## 6. Basic C# Connection Test

The following illustrates the expected connection implementation:

``` csharp
using Oracle.ManagedDataAccess.Client;

string connectionString =
    "User Id=SYSTEM;Password=your_password;" +
    "Data Source=localhost:1521/FREEPDB1;";

using var connection = new OracleConnection(connectionString);

connection.Open();

string version = connection.ServerVersion;
```

A successful call to `Open()` confirms that the application has
established an Oracle database session.

The implementation should include appropriate exception handling and
logging.

Do not log passwords or other connection credentials.

## 7. Connection String Configuration

Do not hardcode database credentials in C# source files.

Use the application's existing connection configuration conventions.

For example, an `appsettings.json` configuration entry could look like:

``` json
{
  "ConnectionStrings": {
    "Oracle": "User Id=SYSTEM;Password=your_password;Data Source=localhost:1521/FREEPDB1;"
  }
}
```

Production credentials should be stored securely using the application's
established secrets-management approach.

The application should support configurable:

-   Hostname or IP address
-   TCP port
-   Oracle service name
-   Username
-   Password

The service name must be used rather than assuming that the database SID
and service name are interchangeable.

## 8. Network Deployment Considerations

The hostname depends on where DatabaseProfiler is running.

  -----------------------------------------------------------------------
  Application location                Connection host
  ----------------------------------- -----------------------------------
  Windows host accessing the Oracle   localhost
  VM through NAT forwarding           

  Application running inside the      localhost
  Oracle Linux VM                     

  Application running on another      Reachable VM IP address or hostname
  computer                            

  Application running on an           Reachable Oracle database server
  enterprise web server               hostname or IP address
  -----------------------------------------------------------------------

In an enterprise environment, the web application server must be able to
reach the Oracle listener over the network.

The database server's firewall and network security rules must permit
the connection.

VirtualBox NAT forwarding is only relevant to this development
environment. It is not an enterprise deployment requirement.

## 9. Implementation Requirements for Copilot

Please implement Oracle support consistently with the existing
database-provider architecture in DatabaseProfiler.

Before making changes:

1.  Examine the existing database-provider abstractions.
2.  Examine how PostgreSQL, MySQL, and Db2 connections are implemented.
3.  Identify the appropriate interfaces, factories, configuration
    classes, and metadata discovery components.
4.  Follow the existing architecture rather than introducing a separate,
    unrelated Oracle implementation.

Oracle support should ultimately provide the same general capabilities
as the other database providers:

-   Establish a database connection.
-   Identify the connected database and server version.
-   Discover schemas.
-   Enumerate tables.
-   Enumerate columns and data types.
-   Discover primary keys and foreign keys.
-   Discover views.
-   Discover stored procedures and functions.
-   Retrieve relevant database metadata.

Use Oracle's system catalog views and data dictionary views as
appropriate.

Consider the distinction between:

-   `USER_*` views
-   `ALL_*` views
-   `DBA_*` views

The application should not require DBA privileges merely to perform
ordinary metadata discovery.

## 10. Initial Testing Plan

Implement connectivity testing before attempting comprehensive metadata
discovery.

The initial test should:

1.  Load the Oracle connection string from configuration.
2.  Create an `OracleConnection`.
3.  Attempt to open the connection.
4.  Retrieve the Oracle server version.
5.  Report success or provide a meaningful diagnostic error.

Once connectivity works, proceed with schema and metadata discovery.

## 11. Important Outstanding Issue

The Oracle installation is complete, but SQL Developer has not yet
connected successfully.

The current error is ORA-17002 (I/O Error).

The following have already been verified:

-   Oracle database is running.
-   Oracle listener is running.
-   Listener is listening on port 1521.
-   FREEPDB1 is registered with the listener.
-   VirtualBox NAT forwarding for port 1521 is configured.
-   Windows can establish a TCP connection to `localhost:1521`.

The remaining task is to establish a successful Oracle client
connection.

Do not redesign or replace the Oracle installation without first
investigating the connection failure.

The .NET provider connection test should be treated as an independent
test of application-level connectivity.

## 12. Planning Notes (Execution + Rollback)

### 12.1 Scope for this implementation pass

- Enable Oracle as a selectable provider in the Connection page.
- Add `Oracle.ManagedDataAccess.Core` as the managed provider package.
- Implement Oracle provider wiring through the existing metadata-provider
  architecture.
- Implement Oracle connectivity validation (`CanConnectAsync`).
- Implement initial Oracle metadata discovery for:
  - database listing (current connected container/service)
  - tables
  - columns
  - object browser (views, functions, procedures)
  - relationships (explicit foreign keys)
  - script browser (`DBMS_METADATA.GET_DDL`)
- Keep advanced reporting/profiling/ERD/script-export support out of
  this pass until connectivity and baseline discovery are stable.

### 12.2 Gate criteria (continue vs rollback)

Continue Oracle implementation only if all of the following hold:

1. Connection page can establish an Oracle session using
   `host[:port]/service-name`.
2. Database list loads without provider exceptions.
3. Tables and columns load for at least one non-system schema.
4. Object browser and relationship browser render without runtime
   failures.

Rollback Oracle changes if:

- Oracle connectivity cannot be established from the app after the
  configured host/port/service/credentials are verified, or
- Core Oracle pages repeatedly fail due provider/runtime incompatibility
  in this environment.

### 12.3 Quick diagnostic checklist for ORA-17002 in this environment

- Verify the app uses Oracle Easy Connect in the form
  `host[:port]/service-name`.
- Confirm that the service name is `FREEPDB1` (not SID-only format).
- Re-verify Windows host access to `localhost:1521`.
- Re-check VM NAT forwarding rule is active and unchanged.
- Test from app/provider even if SQL Developer still fails, because
  JDBC and ODP.NET failure modes differ.

### 12.4 Rollback plan

If rollback is required:

1. Remove Oracle provider registration and resolver wiring.
2. Revert Oracle capability flags and re-disable Oracle in Connection
   UI.
3. Remove Oracle package reference.
4. Re-run build/tests to confirm return to prior baseline behavior.
