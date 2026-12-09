# Oracle Database 26ai — Linux Virtual Machine Installation
## Technical Handoff and Project Status

**Document purpose:** Provide a technical AI agent (GitHub Copilot or otherwise) with the background necessary to continue configuring and validating an Oracle Database Free 26ai installation hosted in a Linux virtual machine on Windows 11 Home.

**Last updated:** December 5, 2026

---

# 1. Project Objective

Establish a working Oracle Database Free 26ai environment running under Oracle Linux in a VirtualBox virtual machine hosted on Windows 11 Home.

The primary purpose is to provide an Oracle database environment for development and testing of a .NET Core Razor Pages application called DatabaseProfiler.

The application is intended to inspect database metadata, including:

- Database instances
- Schemas
- Tables
- Columns
- Primary and foreign keys
- Views
- Stored procedures
- Functions
- Indexes

Oracle will become another supported database platform alongside the existing implementations.

**Important:** The objective is not simply to install Oracle. The database must be accessible from applications running on the Windows host.

# 2. Host Computer Environment

| Component | Configuration |
|---|---|
| Operating System | Windows 11 Home |
| Physical Memory | 16 GB |
| Available C: Drive Space | Approximately 191 GB |
| Virtualization Software | Oracle VirtualBox |
| Virtual Machine OS | Oracle Linux 10.3 |
| Guest Memory | Approximately 8 GB |
| Guest Architecture | x86-64 |

The host computer has limited memory relative to the requirements of running both Windows and a database server.

Avoid recommending excessive VM memory allocation.

# 3. Virtual Machine Configuration

The Linux virtual machine was created using an Oracle Linux 10 installation ISO.

ISO filename:

`OracleLinux-R10-U3-x86_64-dvd.iso`

VirtualBox operating system selection:

`Oracle Linux 10.x (64-bit)`

The Linux graphical desktop was successfully installed and started.

The VM has successfully booted into the Linux desktop.

Networking has been functional.

# 4. Oracle Database Installation

The following Oracle Database Free 26ai RPM was downloaded:

`oracle-ai-database-free-26ai-23.26.4-1.el10.x86_64.rpm`

Package size:

Approximately 1.53 GB.

The package was obtained from Oracle's official download site.

The SHA256 checksum displayed by Oracle was:

`d8981e388a00...`

The complete checksum should be verified against the original Oracle download information if needed.

The RPM installation was eventually completed successfully.

The installation process reported:

`100 %`

The installation returned to the Linux command prompt.

The following connection information was displayed:

```
Connect to Oracle AI Database using one of the connect strings:

oracle26ai/FREEPDB1
oracle26ai
```

This is evidence that the RPM installation completed, but it does not independently establish that database configuration, startup, and network connectivity are all functioning.

# 5. Installation History and Problems

Several installation and configuration problems were encountered.

### 5.1 Linux Prerequisites

Oracle installation prerequisites initially required additional work.

These were eventually resolved, allowing the Oracle RPM installation to complete.

### 5.2 Clipboard Integration

An attempt was made to install software to provide clipboard sharing between Windows and Linux.

This repeatedly failed.

**Decision: Abandon clipboard integration.**

It is not a project requirement. Do not revisit this issue.

The VM will be operated using its own Linux desktop and terminal.

### 5.3 Oracle Database Configuration

Following the RPM installation, attempts were made to establish a database connection.

Problems included:

```
ORA-12162: TNS:net service name is incorrectly specified
```

SQL*Plus also prompted:

```
Enter User name:
```

Some attempts produced no meaningful output.

One diagnostic attempt returned:

```
SID=[]
```

The Oracle listener configuration process had previously reported completion.

However, a functioning database connection from Windows has not yet been demonstrated.

### 5.4 Troubleshooting Approach

Avoid repeating unsuccessful commands without first establishing why they failed.

Do not assume that an Oracle installation failure has occurred simply because a connection attempt failed.

First establish the actual state of:

- Oracle software installation
- Oracle database configuration
- Database instance
- Database services
- Listener
- SQL*Plus environment
- Network connectivity

Use documented Oracle procedures appropriate for Oracle Database Free 26ai on Oracle Linux 10.

# 6. Current Project Status

| Item | Status |
|---|---|
| VirtualBox installation | Complete |
| Oracle Linux installation | Complete |
| Linux graphical desktop | Working |
| Linux networking | Working |
| Oracle prerequisites | Complete |
| Oracle 26ai RPM download | Complete |
| Oracle 26ai RPM installation | Complete |
| Oracle database configuration | Requires verification |
| Database instance startup | Requires verification |
| Listener status | Requires verification |
| Local SQL*Plus connection | Not verified |
| Windows-to-Linux connectivity | Not verified |
| .NET application connectivity | Not tested |

The VM and installed Oracle software should be preserved.

Do not recommend rebuilding the VM unless a specific technical reason establishes that the existing installation cannot be recovered.

# 7. Required Next Steps

Proceed incrementally.

## Step 1 — Establish Oracle Installation State

Determine whether Oracle Database Free 26ai is correctly installed.

Verify:

- Installed RPM package
- Oracle installation directories
- Oracle environment variables
- Oracle database configuration files
- Oracle service definitions

Do not reinstall the RPM.

## Step 2 — Establish Database Configuration

Determine whether the database configuration script completed successfully.

If it did not, identify the correct configuration procedure for this exact Oracle release and Linux distribution.

Determine whether the following database components exist:

- CDB: FREE
- PDB: FREEPDB1

Do not assume they are operational until verified.

## Step 3 — Verify Database Startup

Determine whether the Oracle database service is running.

Check:

- Oracle database service
- Database instance status
- Container database status
- Pluggable database status

The desired result is a functioning Oracle database with FREEPDB1 open and accessible.

## Step 4 — Verify Listener

Determine whether the Oracle listener is running.

The expected default listener port is:

`1521`

Verify that the listener recognizes the appropriate database services.

Do not assume that the listener is functional merely because the installation process reported completion.

## Step 5 — Test SQL*Plus

Establish a successful local connection from inside Linux.

The intended database service connection is:

`localhost:1521/FREEPDB1`

Use an appropriate administrative account and the password established during database configuration.

Verify that SQL queries execute successfully.

## Step 6 — Establish Windows Connectivity

The ultimate requirement is connectivity from Windows applications to Oracle running inside Linux.

Determine the appropriate VirtualBox networking configuration.

If necessary, configure VirtualBox port forwarding.

The intended Windows-side connection parameters should be:

| Parameter | Value |
|---|---|
| Host | localhost |
| Port | 1521 |
| Service Name | FREEPDB1 |
| Database | Oracle Database Free 26ai |

If VirtualBox port forwarding is used, map the Windows host port to the Linux guest's port 1521.

Verify connectivity from Windows independently of the .NET application.

## Step 7 — Test .NET Connectivity

Once Windows connectivity is confirmed, establish a connection using the Oracle .NET provider.

The intended provider is:

`Oracle.ManagedDataAccess.Core`

The application will use the Oracle managed ODP.NET provider.

A representative connection string is:

```
User Id=SYSTEM;
Password=<configured_password>;
Data Source=localhost:1521/FREEPDB1;
```

The actual credentials must be supplied from the database configuration.

Verify that the application can:

1. Establish a connection.
2. Retrieve the Oracle version.
3. Enumerate schemas.
4. Enumerate tables.
5. Retrieve column metadata.

# 8. Development Environment Context

The Oracle installation is intended to support an existing database metadata inspection application.

The application is built using:

- C#
- .NET Core / ASP.NET Core
- Razor Pages
- Visual Studio

Existing database implementations include:

- Microsoft SQL Server
- PostgreSQL
- MySQL
- IBM Db2
- Microsoft Access

SQLite is also planned.

Oracle is the next database platform being added.

The objective is to support database discovery and metadata inspection rather than general-purpose database administration.

# 9. Important Working Instructions for the AI Agent

Please follow these instructions throughout the remaining work.

1. Work from the existing installation.
2. Do not recommend rebuilding the VM without compelling evidence.
3. Do not reinstall Oracle unnecessarily.
4. Provide one operation at a time.
5. Clearly identify whether commands belong in Windows or Linux.
6. Specify whether Linux commands require root privileges.
7. Explain the expected output before asking the user to execute a command.
8. Do not issue multiple unrelated diagnostic commands in one step.
9. Avoid repeating commands that have already failed without identifying what is different about the proposed attempt.
10. Preserve working VM snapshots.
11. Do not introduce optional software or integrations that are not necessary for Oracle connectivity.
12. Prefer official Oracle documentation and procedures.

The user prefers explicit, concise instructions and does not want to be overwhelmed with multiple troubleshooting branches.

When an operation succeeds, establish that success before proceeding to the next operation.

# 10. Definition of Completion

This project is considered successful when all of the following are true:

- Oracle Database Free 26ai is installed.
- Oracle Linux boots successfully.
- Oracle database services start successfully.
- FREEPDB1 is available.
- The listener operates on port 1521.
- SQL*Plus can connect locally.
- Windows can connect to Oracle through the VM.
- A .NET application can connect using Oracle.ManagedDataAccess.Core.
- DatabaseProfiler can enumerate Oracle database metadata.

At that point, take a clean VirtualBox snapshot representing the completed Oracle installation.

---

**Current stopping point: December 5, 2026**

Oracle Database Free 26ai RPM installation completed successfully. The remaining work is to verify database configuration and startup, establish local connectivity, and then establish Windows host connectivity.

Continue from this point.