using System.Data;
using System.Data.OleDb;
using DatabaseProfiler.App.Models;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class MicrosoftAccessObjectAndScriptDiscovery
{
    private const int QueryObjectType = 5;
    private const int FormObjectType = -32768;
    private const int ReportObjectType = -32764;
    private const int MacroObjectType = -32766;
    private const int ModuleObjectType = -32761;

    public static AccessObjectDiscoveryResult DiscoverObjects(OleDbConnection connection)
    {
        try
        {
            var daoCatalog = MicrosoftAccessDaoCatalog.DiscoverObjects(connection.DataSource);
            return new AccessObjectDiscoveryResult(
                daoCatalog.Queries,
                daoCatalog.Forms,
                daoCatalog.Reports,
                daoCatalog.Macros,
                daoCatalog.Modules);
        }
        catch (InvalidOperationException)
        {
            var queries = LoadQueries(connection);
            var forms = LoadObjectsByType(connection, FormObjectType);
            var reports = LoadObjectsByType(connection, ReportObjectType);
            var macros = LoadObjectsByType(connection, MacroObjectType);
            var modules = LoadObjectsByType(connection, ModuleObjectType);

            return new AccessObjectDiscoveryResult(queries, forms, reports, macros, modules);
        }
    }

    public static async Task<string?> DiscoverObjectScriptAsync(
        OleDbConnection connection,
        string objectKind,
        string objectName,
        CancellationToken cancellationToken)
    {
        var kind = objectKind.Trim();
        if (kind.Equals("View", StringComparison.OrdinalIgnoreCase) || kind.Equals("Query", StringComparison.OrdinalIgnoreCase))
        {
            return await BuildQueryScriptAsync(connection, objectName, cancellationToken);
        }

        if (kind.Equals("Function", StringComparison.OrdinalIgnoreCase) || kind.Equals("Macro", StringComparison.OrdinalIgnoreCase))
        {
            return await BuildDefinitionScriptAsync(connection, objectName, "Macro", [MacroObjectType], cancellationToken);
        }

        if (kind.Equals("StoredProcedure", StringComparison.OrdinalIgnoreCase) || kind.Equals("Module", StringComparison.OrdinalIgnoreCase))
        {
            return await BuildDefinitionScriptAsync(connection, objectName, "Module", [ModuleObjectType], cancellationToken);
        }

        if (kind.Equals("Form", StringComparison.OrdinalIgnoreCase))
        {
            return await BuildDefinitionScriptAsync(connection, objectName, "Form", [FormObjectType], cancellationToken);
        }

        if (kind.Equals("Report", StringComparison.OrdinalIgnoreCase))
        {
            return await BuildDefinitionScriptAsync(connection, objectName, "Report", [ReportObjectType], cancellationToken);
        }

        return null;
    }

    private static IReadOnlyList<SchemaObjectEntryModel> LoadQueries(OleDbConnection connection)
    {
        var queryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var views = connection.GetOleDbSchemaTable(OleDbSchemaGuid.Views, null) ?? new DataTable();
            foreach (DataRow row in views.Rows)
            {
                var name = GetString(row, "TABLE_NAME")
                    ?? GetString(row, "VIEW_NAME")
                    ?? GetString(row, "NAME");

                if (IsUserAccessObjectName(name))
                {
                    queryNames.Add(name!);
                }
            }
        }
        catch (OleDbException)
        {
        }

        foreach (var queryName in LoadObjectsByType(connection, QueryObjectType).Select(item => item.Name))
        {
            queryNames.Add(queryName);
        }

        return queryNames
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(name => new SchemaObjectEntryModel
            {
                Name = name,
                SchemaName = string.Empty,
                ScriptAvailable = true
            })
            .ToArray();
    }

    private static IReadOnlyList<SchemaObjectEntryModel> LoadObjectsByType(OleDbConnection connection, params int[] typeCodes)
    {
        if (typeCodes.Length == 0)
        {
            return [];
        }

        try
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var typeCode in typeCodes)
            {
                foreach (var name in LoadObjectNamesFromSystemTable(connection, typeCode))
                {
                    names.Add(name);
                }
            }

            return names
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Select(name => new SchemaObjectEntryModel
                {
                    Name = name,
                    SchemaName = string.Empty,
                    ScriptAvailable = true
                })
                .ToArray();
        }
        catch (OleDbException)
        {
            return [];
        }
        catch (InvalidOperationException)
        {
            return [];
        }
    }

    private static IEnumerable<string> LoadObjectNamesFromSystemTable(OleDbConnection connection, int typeCode)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Name FROM MSysObjects WHERE Type = ? ORDER BY Name";
        command.Parameters.AddWithValue("@p1", typeCode);

        using var reader = command.ExecuteReader();
        if (reader is null)
        {
            yield break;
        }

        var nameOrdinal = reader.GetOrdinal("Name");
        while (reader.Read())
        {
            if (reader.IsDBNull(nameOrdinal))
            {
                continue;
            }

            var name = reader.GetString(nameOrdinal).Trim();
            if (IsUserAccessObjectName(name))
            {
                yield return name;
            }
        }
    }

    private static async Task<string> BuildQueryScriptAsync(
        OleDbConnection connection,
        string queryName,
        CancellationToken cancellationToken)
    {
        var metadata = await LoadObjectMetadataAsync(connection, queryName, [QueryObjectType], cancellationToken);
        var viewDefinition = MicrosoftAccessDaoCatalog.GetQuerySql(connection.DataSource, queryName)
            ?? LoadViewDefinition(connection, queryName);

        var lines = new List<string>
        {
            "-- Microsoft Access Query",
            $"-- Name: {queryName}"
        };

        if (metadata is not null)
        {
            if (metadata.DateCreated.HasValue)
            {
                lines.Add($"-- DateCreated: {metadata.DateCreated:yyyy-MM-dd HH:mm:ss}");
            }

            if (metadata.DateUpdated.HasValue)
            {
                lines.Add($"-- DateUpdated: {metadata.DateUpdated:yyyy-MM-dd HH:mm:ss}");
            }
        }

        lines.Add(string.Empty);

        if (!string.IsNullOrWhiteSpace(viewDefinition))
        {
            lines.Add(viewDefinition.Trim());
            return string.Join(Environment.NewLine, lines);
        }

        lines.Add("-- Query definition text is not available through ACE metadata for this object.");
        lines.Add($"SELECT * FROM [{queryName.Replace("]", "]]", StringComparison.Ordinal)}];");

        return string.Join(Environment.NewLine, lines);
    }

    private static async Task<string> BuildDefinitionScriptAsync(
        OleDbConnection connection,
        string objectName,
        string objectTypeLabel,
        IReadOnlyList<int> typeCodes,
        CancellationToken cancellationToken)
    {
        var metadata = await LoadObjectMetadataAsync(connection, objectName, typeCodes, cancellationToken);
        var daoMetadata = TryLoadDaoObjectMetadata(connection.DataSource, objectTypeLabel, objectName);

        var lines = new List<string>
        {
            $"-- Microsoft Access {objectTypeLabel}",
            $"-- Name: {objectName}"
        };

        var dateCreated = daoMetadata?.DateCreated ?? metadata?.DateCreated;
        var dateUpdated = daoMetadata?.LastUpdated ?? metadata?.DateUpdated;
        if (dateCreated.HasValue)
        {
            lines.Add($"-- DateCreated: {dateCreated:yyyy-MM-dd HH:mm:ss}");
        }

        if (dateUpdated.HasValue)
        {
            lines.Add($"-- DateUpdated: {dateUpdated:yyyy-MM-dd HH:mm:ss}");
        }

        lines.Add(string.Empty);

        var definition = MicrosoftAccessDaoCatalog.GetDefinitionText(connection.DataSource, objectTypeLabel, objectName);
        if (!string.IsNullOrWhiteSpace(definition))
        {
            lines.Add(definition.Trim());
        }
        else
        {
            lines.Add("-- Definition text is unavailable.");
            lines.Add("-- Install Microsoft Access desktop or export the object definition into a supported text format.");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static MicrosoftAccessDaoCatalog.DaoObjectMetadata? TryLoadDaoObjectMetadata(
        string filePath,
        string objectTypeLabel,
        string objectName)
    {
        var containerName = objectTypeLabel switch
        {
            "Form" => "Forms",
            "Report" => "Reports",
            "Macro" => "Scripts",
            "Module" => "Modules",
            _ => null
        };

        if (containerName is null)
        {
            return null;
        }

        try
        {
            return MicrosoftAccessDaoCatalog.GetObjectMetadata(filePath, containerName, objectName);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static string? LoadViewDefinition(OleDbConnection connection, string queryName)
    {
        try
        {
            var views = connection.GetOleDbSchemaTable(OleDbSchemaGuid.Views, [null, null, queryName]) ?? new DataTable();
            if (views.Rows.Count == 0)
            {
                return null;
            }

            var row = views.Rows[0];
            return GetString(row, "VIEW_DEFINITION")
                ?? GetString(row, "DESCRIPTION")
                ?? GetString(row, "COMMAND_TEXT");
        }
        catch (OleDbException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static async Task<AccessObjectMetadata?> LoadObjectMetadataAsync(
        OleDbConnection connection,
        string objectName,
        IReadOnlyList<int> typeCodes,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(objectName) || typeCodes.Count == 0)
        {
            return null;
        }

        try
        {
            var placeholders = string.Join(", ", typeCodes.Select(_ => "?"));
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT TOP 1 Name, Type, DateCreate, DateUpdate FROM MSysObjects WHERE Name = ? AND Type IN ({placeholders}) ORDER BY DateUpdate DESC";
            command.Parameters.AddWithValue("@p0", objectName);
            foreach (var typeCode in typeCodes)
            {
                command.Parameters.AddWithValue("@p", typeCode);
            }

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (reader is null || !await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            var createdOrdinal = reader.GetOrdinal("DateCreate");
            var updatedOrdinal = reader.GetOrdinal("DateUpdate");

            return new AccessObjectMetadata
            {
                DateCreated = await reader.IsDBNullAsync(createdOrdinal, cancellationToken) ? null : reader.GetDateTime(createdOrdinal),
                DateUpdated = await reader.IsDBNullAsync(updatedOrdinal, cancellationToken) ? null : reader.GetDateTime(updatedOrdinal)
            };
        }
        catch (OleDbException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static string? GetString(DataRow row, string columnName)
    {
        var actualColumnName = row.Table.Columns
            .Cast<DataColumn>()
            .FirstOrDefault(column => string.Equals(column.ColumnName, columnName, StringComparison.OrdinalIgnoreCase))
            ?.ColumnName;

        if (actualColumnName is null || row[actualColumnName] == DBNull.Value)
        {
            return null;
        }

        var value = Convert.ToString(row[actualColumnName])?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static bool IsUserAccessObjectName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return !name.StartsWith("MSys", StringComparison.OrdinalIgnoreCase)
               && !name.StartsWith("~", StringComparison.Ordinal)
               && !name.StartsWith("USys", StringComparison.OrdinalIgnoreCase);
    }

    internal sealed record AccessObjectDiscoveryResult(
        IReadOnlyList<SchemaObjectEntryModel> Queries,
        IReadOnlyList<SchemaObjectEntryModel> Forms,
        IReadOnlyList<SchemaObjectEntryModel> Reports,
        IReadOnlyList<SchemaObjectEntryModel> Macros,
        IReadOnlyList<SchemaObjectEntryModel> Modules);

    private sealed class AccessObjectMetadata
    {
        public DateTime? DateCreated { get; init; }

        public DateTime? DateUpdated { get; init; }
    }
}
