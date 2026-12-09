using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using System.Data.OleDb;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class MicrosoftAccessConstraintDiscovery
{
    public static async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await using var oleConnection = await MicrosoftAccessMetadataProvider.OpenConnectionAsync(connection, cancellationToken);

        return DiscoverConstraints(oleConnection);
    }

    public static ConstraintBrowserViewModel DiscoverConstraints(OleDbConnection oleConnection)
    {
        ArgumentNullException.ThrowIfNull(oleConnection);

        var constraints = new List<ConstraintModel>();

        // Load all constraint types
        constraints.AddRange(LoadPrimaryKeyConstraints(oleConnection));
        constraints.AddRange(LoadForeignKeyConstraints(oleConnection));
        constraints.AddRange(LoadUniqueConstraints(oleConnection));
        // Microsoft Access has limited constraint support
        constraints.AddRange(LoadNotNullConstraints(oleConnection));

        return new ConstraintBrowserViewModel
        {
            ServerName = string.Empty,
            DatabaseName = string.Empty,
            Constraints = constraints
        };
    }

    private static List<ConstraintModel> LoadPrimaryKeyConstraints(OleDbConnection oleConnection)
    {
        var constraints = new List<ConstraintModel>();

        try
        {
            var command = oleConnection.CreateCommand();
            command.CommandText = """
                SELECT
                    MSysObjects.Name AS TableName,
                    MSysObjects.ObjectId,
                    MSysIndexes.Name AS IndexName
                FROM MSysObjects
                INNER JOIN MSysIndexes ON MSysObjects.ObjectId = MSysIndexes.ObjectId
                WHERE MSysObjects.Type = 1
                  AND MSysIndexes.Primary = True
                ORDER BY MSysObjects.Name, MSysIndexes.Name
                """;

            var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var tableName = reader.GetString(0);
                var tableId = reader.GetInt32(1);
                var indexName = reader.GetString(2);

                // Get columns in this primary key index
                var columns = GetIndexColumns(oleConnection, tableId, indexName);

                constraints.Add(new ConstraintModel
                {
                    Type = ConstraintType.PrimaryKey,
                    Name = indexName,
                    SchemaName = string.Empty,  // Access doesn't have schemas
                    TableName = tableName,
                    Columns = string.Join(", ", columns),
                    IsEnabled = true,
                    IsValidated = true
                });
            }

            reader.Close();
            command.Dispose();
        }
        catch (OleDbException)
        {
            // System tables may not be accessible; return empty list
        }

        return constraints;
    }

    private static List<ConstraintModel> LoadForeignKeyConstraints(OleDbConnection oleConnection)
    {
        var constraints = new List<ConstraintModel>();

        try
        {
            var command = oleConnection.CreateCommand();
            command.CommandText = """
                SELECT
                    MSysRelationships.szObject AS ChildTable,
                    MSysRelationships.szColumn AS ChildColumn,
                    MSysRelationships.szReferencedObject AS ReferencedTable,
                    MSysRelationships.szReferencedColumn AS ReferencedColumn,
                    MSysRelationships.grbit AS Flags
                FROM MSysRelationships
                ORDER BY MSysRelationships.szObject, MSysRelationships.szColumn
                """;

            var reader = command.ExecuteReader();
            var fkGroups = new Dictionary<string, (List<string> ChildCols, List<string> RefCols, string RefTable)>();

            while (reader.Read())
            {
                var childTable = reader.GetString(0);
                var childColumn = reader.GetString(1);
                var refTable = reader.GetString(2);
                var refColumn = reader.GetString(3);

                var key = $"{childTable}_{refTable}";
                if (!fkGroups.ContainsKey(key))
                {
                    fkGroups[key] = (new List<string>(), new List<string>(), refTable);
                }

                fkGroups[key].ChildCols.Add(childColumn);
                fkGroups[key].RefCols.Add(refColumn);
            }

            reader.Close();
            command.Dispose();

            var fkCounter = 1;
            foreach (var group in fkGroups)
            {
                var parts = group.Key.Split('_');
                var childTable = parts[0];
                var refTable = group.Value.RefTable;

                constraints.Add(new ConstraintModel
                {
                    Type = ConstraintType.ForeignKey,
                    Name = $"FK_{childTable}_{refTable}_{fkCounter}",
                    SchemaName = string.Empty,
                    TableName = childTable,
                    Columns = string.Join(", ", group.Value.ChildCols),
                    ReferencedSchema = string.Empty,
                    ReferencedTable = refTable,
                    ReferencedColumns = string.Join(", ", group.Value.RefCols),
                    DeleteAction = "RESTRICT",  // Access doesn't expose this via schema
                    IsEnabled = true,
                    IsValidated = true
                });

                fkCounter++;
            }
        }
        catch (OleDbException)
        {
            // System tables may not be accessible; return empty list
        }

        return constraints;
    }

    private static List<ConstraintModel> LoadUniqueConstraints(OleDbConnection oleConnection)
    {
        var constraints = new List<ConstraintModel>();

        try
        {
            var command = oleConnection.CreateCommand();
            command.CommandText = """
                SELECT
                    MSysObjects.Name AS TableName,
                    MSysObjects.ObjectId,
                    MSysIndexes.Name AS IndexName,
                    MSysIndexes.Unique
                FROM MSysObjects
                INNER JOIN MSysIndexes ON MSysObjects.ObjectId = MSysIndexes.ObjectId
                WHERE MSysObjects.Type = 1
                  AND MSysIndexes.Unique = True
                  AND MSysIndexes.Primary = False
                ORDER BY MSysObjects.Name, MSysIndexes.Name
                """;

            var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var tableName = reader.GetString(0);
                var tableId = reader.GetInt32(1);
                var indexName = reader.GetString(2);

                // Get columns in this unique index
                var columns = GetIndexColumns(oleConnection, tableId, indexName);

                constraints.Add(new ConstraintModel
                {
                    Type = ConstraintType.Unique,
                    Name = indexName,
                    SchemaName = string.Empty,
                    TableName = tableName,
                    Columns = string.Join(", ", columns),
                    IsEnabled = true,
                    IsValidated = true
                });
            }

            reader.Close();
            command.Dispose();
        }
        catch (OleDbException)
        {
            // System tables may not be accessible; return empty list
        }

        return constraints;
    }

    private static List<ConstraintModel> LoadNotNullConstraints(OleDbConnection oleConnection)
    {
        // Access doesn't expose NOT NULL constraints via schema; we infer from AllowZeroLength and Required properties
        // This is best done via TableDef objects, but for schema discovery we have limited options
        // Return empty list as Access doesn't provide NOT NULL constraints via ODBC schema
        return [];
    }

    private static List<string> GetIndexColumns(OleDbConnection oleConnection, int tableId, string indexName)
    {
        var columns = new List<string>();

        try
        {
            var command = oleConnection.CreateCommand();
            command.CommandText = $"""
                SELECT MSysIndexColumns.ColName
                FROM MSysIndexColumns
                INNER JOIN MSysIndexes ON MSysIndexColumns.IdxId = MSysIndexes.IdxId
                WHERE MSysIndexes.ObjectId = {tableId}
                  AND MSysIndexes.Name = '{EscapeString(indexName)}'
                ORDER BY MSysIndexColumns.ColIndex
                """;

            var reader = command.ExecuteReader();
            while (reader.Read())
            {
                columns.Add(reader.GetString(0));
            }

            reader.Close();
            command.Dispose();
        }
        catch (OleDbException)
        {
            // If system tables aren't accessible, return empty list
        }

        return columns;
    }

    private static string EscapeString(string value)
    {
        return value?.Replace("'", "''") ?? string.Empty;
    }
}
