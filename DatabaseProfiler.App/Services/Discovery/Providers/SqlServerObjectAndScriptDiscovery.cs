using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Microsoft.Data.SqlClient;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class SqlServerObjectAndScriptDiscovery
{
    public static async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var tables = await SqlServerTableAndColumnDiscovery.LoadTablesAsync(connection, databaseName, cancellationToken);
        var views = await LoadObjectEntriesAsync(connection, databaseName, new[] { "V" }, cancellationToken);
        var storedProcedures = await LoadObjectEntriesAsync(connection, databaseName, new[] { "P" }, cancellationToken);
        var functions = await LoadFunctionsAsync(connection, databaseName, cancellationToken);
        var userDefinedTypes = await LoadUserDefinedTypesAsync(connection, databaseName, cancellationToken);

        return new SchemaBrowserViewModel
        {
            ServerName = connection.ServerName,
            DatabaseName = databaseName,
            FunctionCount = functions.Count,
            Functions = functions,
            StoredProcedureCount = storedProcedures.Count,
            StoredProcedures = storedProcedures,
            TableCount = tables.Count,
            Tables = tables,
            ViewCount = views.Count,
            Views = views,
            UserDefinedTypeCount = userDefinedTypes.Count,
            UserDefinedTypes = userDefinedTypes
        };
    }

    public static async Task<string?> DiscoverObjectScriptAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        if (objectKind.Equals("UserDefinedType", StringComparison.OrdinalIgnoreCase))
        {
            return await LoadUserDefinedTypeScriptAsync(connection, databaseName, objectSchemaName, objectName, cancellationToken);
        }

        var connectionString = connection.BuildConnectionString(databaseName);

        await using var sqlConnection = new SqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT TOP (1)
                COALESCE(sm.definition, OBJECT_DEFINITION(o.object_id)) AS ScriptText
            FROM sys.objects o
            INNER JOIN sys.schemas s ON s.schema_id = o.schema_id
            LEFT JOIN sys.sql_modules sm ON sm.object_id = o.object_id
            WHERE s.name = @SchemaName
              AND o.name = @ObjectName
              AND o.type IN ({0})
            ORDER BY o.type;
            """;

        foreach (var (parameterName, parameterValue) in GetObjectTypeParameters(objectKind))
        {
            command.Parameters.Add(new SqlParameter(parameterName, System.Data.SqlDbType.NVarChar, 2) { Value = parameterValue });
        }

        command.Parameters.Add(new SqlParameter("@SchemaName", System.Data.SqlDbType.NVarChar, 128) { Value = objectSchemaName });
        command.Parameters.Add(new SqlParameter("@ObjectName", System.Data.SqlDbType.NVarChar, 128) { Value = objectName });
        command.CommandText = string.Format(command.CommandText, string.Join(", ", GetObjectTypeParameters(objectKind).Select(parameter => parameter.ParameterName)));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var scriptOrdinal = reader.GetOrdinal("ScriptText");
        return await reader.IsDBNullAsync(scriptOrdinal, cancellationToken) ? null : reader.GetString(scriptOrdinal);
    }

    private static async Task<List<SchemaObjectEntryModel>> LoadFunctionsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        return await LoadObjectEntriesAsync(connection, databaseName, new[] { "FN", "IF", "TF" }, cancellationToken);
    }

    private static async Task<List<SchemaObjectEntryModel>> LoadObjectEntriesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        IReadOnlyCollection<string> objectTypes,
        CancellationToken cancellationToken)
    {
        var items = new List<SchemaObjectEntryModel>();
        var connectionString = connection.BuildConnectionString(databaseName);

        await using var sqlConnection = new SqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT s.name AS SchemaName, o.name AS ObjectName
            FROM sys.objects o
            INNER JOIN sys.schemas s ON s.schema_id = o.schema_id
            WHERE o.type IN ({0})
            ORDER BY s.name, o.name;
            """;
        var parameters = new List<string>();
        for (var i = 0; i < objectTypes.Count; i++)
        {
            var parameterName = $"@ObjectType{i}";
            parameters.Add(parameterName);
            command.Parameters.Add(new SqlParameter(parameterName, System.Data.SqlDbType.NVarChar, 2) { Value = objectTypes.ElementAt(i) });
        }

        command.CommandText = string.Format(command.CommandText, string.Join(", ", parameters));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var schemaNameOrdinal = reader.GetOrdinal("SchemaName");
        var objectNameOrdinal = reader.GetOrdinal("ObjectName");

        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(new SchemaObjectEntryModel
            {
                Name = reader.GetString(objectNameOrdinal),
                SchemaName = reader.GetString(schemaNameOrdinal)
            });
        }

        return items.OrderBy(item => item.SchemaName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static async Task<List<UserDefinedTypeModel>> LoadUserDefinedTypesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var userDefinedTypes = new List<UserDefinedTypeModel>();
        var connectionString = connection.BuildConnectionString(databaseName);

        await using var sqlConnection = new SqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT 
                s.name AS SchemaName,
                t.name AS TypeName,
                bt.name AS BaseTypeName,
                t.max_length AS MaxLength,
                t.precision AS PrecisionValue,
                t.scale AS ScaleValue
            FROM sys.types t
            INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
            LEFT JOIN sys.types bt ON bt.user_type_id = t.system_type_id AND bt.user_type_id = bt.system_type_id
            WHERE t.is_user_defined = 1
            ORDER BY s.name, t.name;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var schemaNameOrdinal = reader.GetOrdinal("SchemaName");
        var typeNameOrdinal = reader.GetOrdinal("TypeName");
        var baseTypeNameOrdinal = reader.GetOrdinal("BaseTypeName");
        var maxLengthOrdinal = reader.GetOrdinal("MaxLength");
        var precisionOrdinal = reader.GetOrdinal("PrecisionValue");
        var scaleOrdinal = reader.GetOrdinal("ScaleValue");

        while (await reader.ReadAsync(cancellationToken))
        {
            userDefinedTypes.Add(new UserDefinedTypeModel
            {
                SchemaName = reader.GetString(schemaNameOrdinal),
                Name = reader.GetString(typeNameOrdinal),
                BaseTypeName = reader.IsDBNull(baseTypeNameOrdinal) ? string.Empty : reader.GetString(baseTypeNameOrdinal),
                MaxLength = reader.IsDBNull(maxLengthOrdinal) ? null : reader.GetInt16(maxLengthOrdinal),
                Precision = reader.IsDBNull(precisionOrdinal) ? null : reader.GetByte(precisionOrdinal),
                Scale = reader.IsDBNull(scaleOrdinal) ? null : reader.GetByte(scaleOrdinal)
            });
        }

        return userDefinedTypes;
    }

    private static async Task<string?> LoadUserDefinedTypeScriptAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        var connectionString = connection.BuildConnectionString(databaseName);

        await using var sqlConnection = new SqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT 
                s.name AS SchemaName,
                t.name AS TypeName,
                bt.name AS BaseTypeName,
                t.max_length AS MaxLength,
                t.precision AS PrecisionValue,
                t.scale AS ScaleValue,
                t.is_nullable AS IsNullable,
                t.is_table_type AS IsTableType
            FROM sys.types t
            INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
            LEFT JOIN sys.types bt ON bt.user_type_id = t.system_type_id AND bt.user_type_id = bt.system_type_id
            WHERE t.is_user_defined = 1
              AND s.name = @SchemaName
              AND t.name = @TypeName;
            """;

        command.Parameters.Add(new SqlParameter("@SchemaName", System.Data.SqlDbType.NVarChar, 128) { Value = objectSchemaName });
        command.Parameters.Add(new SqlParameter("@TypeName", System.Data.SqlDbType.NVarChar, 128) { Value = objectName });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var schemaName = reader.GetString(reader.GetOrdinal("SchemaName"));
        var typeName = reader.GetString(reader.GetOrdinal("TypeName"));
        var isTableType = reader.GetBoolean(reader.GetOrdinal("IsTableType"));

        if (isTableType)
        {
            return await LoadTableTypeScriptAsync(sqlConnection, schemaName, typeName, cancellationToken);
        }

        var baseTypeName = reader.IsDBNull(reader.GetOrdinal("BaseTypeName")) ? "sql_variant" : reader.GetString(reader.GetOrdinal("BaseTypeName"));
        var maxLength = reader.IsDBNull(reader.GetOrdinal("MaxLength")) ? (int?)null : reader.GetInt16(reader.GetOrdinal("MaxLength"));
        var precision = reader.IsDBNull(reader.GetOrdinal("PrecisionValue")) ? (int?)null : reader.GetByte(reader.GetOrdinal("PrecisionValue"));
        var scale = reader.IsDBNull(reader.GetOrdinal("ScaleValue")) ? (int?)null : reader.GetByte(reader.GetOrdinal("ScaleValue"));
        var isNullable = reader.GetBoolean(reader.GetOrdinal("IsNullable"));

        var typeSpec = FormatTypeSpecification(baseTypeName, maxLength, precision, scale);
        var nullSpec = isNullable ? "NULL" : "NOT NULL";

        return $"CREATE TYPE [{schemaName}].[{typeName}] FROM {typeSpec} {nullSpec};";
    }

    private static async Task<string> LoadTableTypeScriptAsync(
        SqlConnection sqlConnection,
        string schemaName,
        string typeName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT 
                c.column_id AS ColumnId,
                c.name AS ColumnName,
                t.name AS DataType,
                c.max_length AS MaxLength,
                c.precision AS PrecisionValue,
                c.scale AS ScaleValue,
                c.is_nullable AS IsNullable,
                c.is_identity AS IsIdentity,
                CASE 
                    WHEN pk.column_id IS NOT NULL THEN 1 
                    ELSE 0 
                END AS IsPrimaryKey
            FROM sys.table_types tt
            INNER JOIN sys.schemas s ON s.schema_id = tt.schema_id
            INNER JOIN sys.columns c ON c.object_id = tt.type_table_object_id
            INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
            LEFT JOIN sys.indexes i ON i.object_id = tt.type_table_object_id AND i.is_primary_key = 1
            LEFT JOIN sys.index_columns pk ON pk.object_id = i.object_id AND pk.index_id = i.index_id AND pk.column_id = c.column_id
            WHERE s.name = @SchemaName
              AND tt.name = @TypeName
            ORDER BY c.column_id;
            """;

        command.Parameters.Add(new SqlParameter("@SchemaName", System.Data.SqlDbType.NVarChar, 128) { Value = schemaName });
        command.Parameters.Add(new SqlParameter("@TypeName", System.Data.SqlDbType.NVarChar, 128) { Value = typeName });

        var columns = new List<string>();
        var primaryKeyColumns = new List<string>();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var columnName = reader.GetString(reader.GetOrdinal("ColumnName"));
            var dataType = reader.GetString(reader.GetOrdinal("DataType"));
            var maxLength = reader.IsDBNull(reader.GetOrdinal("MaxLength")) ? (int?)null : reader.GetInt16(reader.GetOrdinal("MaxLength"));
            var precision = reader.IsDBNull(reader.GetOrdinal("PrecisionValue")) ? (int?)null : reader.GetByte(reader.GetOrdinal("PrecisionValue"));
            var scale = reader.IsDBNull(reader.GetOrdinal("ScaleValue")) ? (int?)null : reader.GetByte(reader.GetOrdinal("ScaleValue"));
            var isNullable = reader.GetBoolean(reader.GetOrdinal("IsNullable"));
            var isIdentity = reader.GetBoolean(reader.GetOrdinal("IsIdentity"));
            var isPrimaryKey = reader.GetInt32(reader.GetOrdinal("IsPrimaryKey")) == 1;

            var typeSpec = FormatTypeSpecification(dataType, maxLength, precision, scale);
            var identitySpec = isIdentity ? " IDENTITY(1,1)" : "";
            var nullSpec = isNullable ? " NULL" : " NOT NULL";

            columns.Add($"    [{columnName}] {typeSpec}{identitySpec}{nullSpec}");

            if (isPrimaryKey)
            {
                primaryKeyColumns.Add($"[{columnName}]");
            }
        }

        var script = $"CREATE TYPE [{schemaName}].[{typeName}] AS TABLE\r\n(\r\n";
        script += string.Join(",\r\n", columns);

        if (primaryKeyColumns.Count > 0)
        {
            script += ",\r\n    PRIMARY KEY (" + string.Join(", ", primaryKeyColumns) + ")";
        }

        script += "\r\n);";

        return script;
    }

    private static string FormatTypeSpecification(string dataTypeName, int? maxLength, int? precision, int? scale)
    {
        if (maxLength.HasValue && maxLength.Value > 0)
        {
            if (dataTypeName.StartsWith("nvar", StringComparison.OrdinalIgnoreCase) ||
                dataTypeName.StartsWith("ncha", StringComparison.OrdinalIgnoreCase))
            {
                var displayLength = maxLength.Value == -1 ? "max" : (maxLength.Value / 2).ToString();
                return $"{dataTypeName}({displayLength})";
            }

            if (dataTypeName.Contains("var", StringComparison.OrdinalIgnoreCase) ||
                dataTypeName.Contains("char", StringComparison.OrdinalIgnoreCase) ||
                dataTypeName.Contains("binary", StringComparison.OrdinalIgnoreCase))
            {
                var displayLength = maxLength.Value == -1 ? "max" : maxLength.Value.ToString();
                return $"{dataTypeName}({displayLength})";
            }
        }

        if (precision.HasValue && scale.HasValue &&
            (dataTypeName.Equals("decimal", StringComparison.OrdinalIgnoreCase) ||
             dataTypeName.Equals("numeric", StringComparison.OrdinalIgnoreCase)))
        {
            return $"{dataTypeName}({precision},{scale})";
        }

        return dataTypeName;
    }

    private static IReadOnlyList<(string ParameterName, string ParameterValue)> GetObjectTypeParameters(string objectKind)
    {
        return objectKind.Trim().ToLowerInvariant() switch
        {
            "view" => [("@ObjectType0", "V")],
            "function" => [("@ObjectType0", "FN"), ("@ObjectType1", "IF"), ("@ObjectType2", "TF")],
            "storedprocedure" => [("@ObjectType0", "P")],
            _ => throw new InvalidOperationException($"Unsupported object kind '{objectKind}'.")
        };
    }
}
