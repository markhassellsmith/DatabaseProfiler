I have installed IBM Db2 Community Edition 12.1.6 locally on Windows 11.

I have successfully established a connection using DBeaver.

Connection information:

- Platform: IBM Db2 LUW
- Host: localhost
- Port: 25000
- Database: SAMPLE
- Instance: DB2
- Instance copy: DB2COPY1

For .NET connectivity, use IBM's native ADO.NET provider:

NuGet: Net.IBM.Data.Db2
Namespace: IBM.Data.Db2
Connection class: DB2Connection

Connection string format:

Server=localhost:25000;Database=SAMPLE;UID=...;PWD=...;

DatabaseProfiler must be able to enumerate Db2 databases, schemas, tables, views, columns, data types, primary keys, foreign keys, indexes, and stored procedures.

Please examine the existing DatabaseProfiler architecture and its database-provider abstraction before making changes.

Preserve existing PostgreSQL, MySQL, SQL Server, and other provider implementations.

Do not introduce SQL Server-specific assumptions into the Db2 implementation.