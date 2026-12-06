using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using System.Text;

namespace DatabaseProfiler.App.Services.Reporting;

/// <summary>
/// Service for generating Entity-Relationship Diagrams in multiple formats.
/// </summary>
public sealed class ErdGenerationService
{
    private readonly SchemaDiscoveryService _schemaDiscoveryService;

    public ErdGenerationService(SchemaDiscoveryService schemaDiscoveryService)
    {
        _schemaDiscoveryService = schemaDiscoveryService ?? throw new ArgumentNullException(nameof(schemaDiscoveryService));
    }

    /// <summary>
    /// Generates SQL DDL script for importing into Microsoft Visio.
    /// </summary>
    public async Task<string> GenerateSqlDdl(
        ConnectionSessionModel connection,
        string databaseName,
        List<string> selectedTableIds,
        bool includeExplicitFKs,
        bool includeSuggestedRelationships,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(selectedTableIds);

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new ArgumentException("Database name is required.", nameof(databaseName));
        }

        if (selectedTableIds.Count == 0)
        {
            throw new ArgumentException("At least one table must be selected.", nameof(selectedTableIds));
        }

        // Load table and column metadata
        var allTables = await _schemaDiscoveryService.DiscoverTablesAsync(connection, databaseName, cancellationToken);
        var selectedTables = ParseSelectedTables(allTables, selectedTableIds);

        // Load relationships
        var relationships = await _schemaDiscoveryService.DiscoverRelationshipsAsync(
            connection,
            databaseName,
            cancellationToken);

        // Filter relationships to only those between selected tables
        var relevantRelationships = relationships.Relationships
            .Where(r => IsTableSelected(r.ParentSchema, r.ParentTable, selectedTableIds) &&
                       IsTableSelected(r.ChildSchema, r.ChildTable, selectedTableIds))
            .ToList();

        var explicitFKs = relevantRelationships
            .Where(r => r.Type == RelationshipType.Explicit)
            .ToList();

        var suggestedFKs = relevantRelationships
            .Where(r => r.Type == RelationshipType.Suggested)
            .ToList();

        // Generate SQL DDL
        var sb = new StringBuilder();

        // Header
        sb.AppendLine("-- ========================================================================");
        sb.AppendLine("-- Entity-Relationship Diagram Export (SQL DDL)");
        sb.AppendLine("-- ========================================================================");
        sb.AppendLine($"-- Database:  {databaseName}");
        sb.AppendLine($"-- Server:    {connection.ServerName}");
        sb.AppendLine($"-- Generated: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
        sb.AppendLine($"-- Tables:    {selectedTables.Count}");
        sb.AppendLine($"-- Explicit Foreign Keys: {explicitFKs.Count}");
        sb.AppendLine($"-- Suggested Relationships: {suggestedFKs.Count}");
        sb.AppendLine("-- ========================================================================");
        sb.AppendLine();
        sb.AppendLine("-- USAGE:");
        sb.AppendLine("-- 1. Open Microsoft Visio Professional");
        sb.AppendLine("-- 2. File → New → Database Model Diagram");
        sb.AppendLine("-- 3. Database → Reverse Engineer");
        sb.AppendLine("-- 4. Select this .sql file");
        sb.AppendLine("-- 5. Visio will generate a professional ERD with crow's foot notation");
        sb.AppendLine("--");
        sb.AppendLine("-- NOTE: This script is for documentation/diagramming purposes.");
        sb.AppendLine("--       Execute with caution if applying to an actual database.");
        sb.AppendLine("-- ========================================================================");
        sb.AppendLine();

        // Generate CREATE TABLE statements for each selected table
        foreach (var table in selectedTables)
        {
            // Load columns for this table
            var browserViewModel = await _schemaDiscoveryService.DiscoverColumnBrowserAsync(
                connection,
                databaseName,
                allTables,
                table.SchemaName,
                table.Name,
                cancellationToken);

            var columns = browserViewModel.Columns;

            sb.AppendLine("-- ========================================================================");
            sb.AppendLine($"-- Table: {table.DisplayName}");
            sb.AppendLine($"-- Rows: {table.RowCount:N0} | Columns: {table.ColumnCount}");
            sb.AppendLine("-- ========================================================================");
            sb.AppendLine($"CREATE TABLE {QuoteQualifiedIdentifier(connection.ProviderType, table.SchemaName, table.Name)} (");

            var pkColumns = columns.Where(c => c.IsPrimaryKey).ToList();
            for (int i = 0; i < columns.Count; i++)
            {
                var column = columns[i];
                var comma = i < columns.Count - 1 || pkColumns.Count > 0 ? "," : "";
                var dataType = FormatColumnDataType(connection.ProviderType, column);
                var nullability = column.IsNullable ? "NULL" : "NOT NULL";
                var identity = FormatIdentity(connection.ProviderType, column);

                sb.AppendLine($"    {QuoteIdentifier(connection.ProviderType, column.Name)} {dataType} {nullability}{identity}{comma}");
            }

            if (pkColumns.Count > 0)
            {
                var pkColumnNames = string.Join(", ", pkColumns.Select(c => QuoteIdentifier(connection.ProviderType, c.Name)));
                sb.AppendLine($"    CONSTRAINT {QuoteIdentifier(connection.ProviderType, $"PK_{table.Name}")} PRIMARY KEY ({pkColumnNames})");
            }

            sb.AppendLine(");");
            sb.AppendLine();
        }

        // Generate explicit FK constraints
        if (includeExplicitFKs && explicitFKs.Count > 0)
        {
            sb.AppendLine("-- ========================================================================");
            sb.AppendLine("-- FOREIGN KEY CONSTRAINTS (Explicit Relationships)");
            sb.AppendLine("-- ========================================================================");
            sb.AppendLine();

            foreach (var fk in explicitFKs)
            {
                var constraintName = !string.IsNullOrWhiteSpace(fk.ConstraintName)
                    ? fk.ConstraintName
                    : $"FK_{fk.ChildTable}_{fk.ParentTable}";

                sb.AppendLine($"-- {fk.RelationshipDisplay} ({fk.Cardinality})");
                sb.AppendLine($"ALTER TABLE {QuoteQualifiedIdentifier(connection.ProviderType, fk.ChildSchema, fk.ChildTable)}");
                sb.AppendLine($"    ADD CONSTRAINT {QuoteIdentifier(connection.ProviderType, constraintName)}");
                sb.AppendLine($"    FOREIGN KEY ({QuoteIdentifier(connection.ProviderType, fk.ChildColumn)})");
                sb.AppendLine($"    REFERENCES {QuoteQualifiedIdentifier(connection.ProviderType, fk.ParentSchema, fk.ParentTable)} ({QuoteIdentifier(connection.ProviderType, fk.ParentColumn)})");

                if (!string.IsNullOrWhiteSpace(fk.DeleteAction))
                {
                    sb.AppendLine($"    ON DELETE {fk.DeleteAction}");
                }
                if (!string.IsNullOrWhiteSpace(fk.UpdateAction))
                {
                    sb.AppendLine($"    ON UPDATE {fk.UpdateAction}");
                }

                sb.AppendLine(";");
                sb.AppendLine();
            }
        }

        // Generate suggested relationships as comments
        if (includeSuggestedRelationships && suggestedFKs.Count > 0)
        {
            sb.AppendLine("-- ========================================================================");
            sb.AppendLine("-- SUGGESTED RELATIONSHIPS (Inferred from Naming Patterns)");
            sb.AppendLine("-- ========================================================================");
            sb.AppendLine("--");
            sb.AppendLine("-- These relationships are NOT actual foreign key constraints in the database.");
            sb.AppendLine("-- They have been inferred based on column naming patterns and data types.");
            sb.AppendLine("-- Review carefully before uncommenting and applying to your database.");
            sb.AppendLine("--");
            sb.AppendLine("-- Confidence Levels:");
            sb.AppendLine("--   High   = Exact table name match (e.g., CustomerID → Customer.CustomerID)");
            sb.AppendLine("--   Medium = Partial pattern or ID suffix (e.g., CustID → Customer.CustomerID)");
            sb.AppendLine("--   Low    = Weak indicators or data type match only");
            sb.AppendLine("-- ========================================================================");
            sb.AppendLine();

            foreach (var suggested in suggestedFKs)
            {
                var constraintName = $"FK_{suggested.ChildTable}_{suggested.ParentTable}_Suggested";

                sb.AppendLine($"-- SUGGESTED ({suggested.ConfidenceDisplay} Confidence): {suggested.RelationshipDisplay}");
                sb.AppendLine($"-- {suggested.Cardinality}");
                sb.AppendLine($"-- ALTER TABLE {QuoteQualifiedIdentifier(connection.ProviderType, suggested.ChildSchema, suggested.ChildTable)}");
                sb.AppendLine($"--     ADD CONSTRAINT {QuoteIdentifier(connection.ProviderType, constraintName)}");
                sb.AppendLine($"--     FOREIGN KEY ({QuoteIdentifier(connection.ProviderType, suggested.ChildColumn)})");
                sb.AppendLine($"--     REFERENCES {QuoteQualifiedIdentifier(connection.ProviderType, suggested.ParentSchema, suggested.ParentTable)} ({QuoteIdentifier(connection.ProviderType, suggested.ParentColumn)});");
                sb.AppendLine();
            }
        }

        sb.AppendLine("-- ========================================================================");
        sb.AppendLine("-- END OF SCRIPT");
        sb.AppendLine("-- ========================================================================");

        return sb.ToString();
    }

    /// <summary>
    /// Parses selected table IDs and returns matching table models.
    /// </summary>
    private static List<SchemaTableModel> ParseSelectedTables(
        IReadOnlyList<SchemaTableModel> allTables,
        List<string> selectedTableIds)
    {
        var selectedTables = new List<SchemaTableModel>();

        foreach (var id in selectedTableIds)
        {
            var parts = id.Split('|', 2, StringSplitOptions.TrimEntries);
            string? schemaName;
            string tableName;

            if (parts.Length == 2)
            {
                schemaName = parts[0];
                tableName = parts[1];
            }
            else
            {
                schemaName = string.Empty;
                tableName = parts[0];
            }

            var table = allTables.FirstOrDefault(t =>
                t.SchemaName.Equals(schemaName ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                t.Name.Equals(tableName, StringComparison.OrdinalIgnoreCase))
                ?? allTables.FirstOrDefault(t => t.Name.Equals(tableName, StringComparison.OrdinalIgnoreCase));

            if (table != null)
            {
                selectedTables.Add(table);
            }
        }

        return selectedTables;
    }

    /// <summary>
    /// Checks if a table is in the selected list.
    /// </summary>
    private static bool IsTableSelected(string schemaName, string tableName, List<string> selectedTableIds)
    {
        var schemaQualifiedValue = $"{schemaName}|{tableName}";
        var schemaLessValue = tableName;
        return selectedTableIds.Contains(schemaQualifiedValue, StringComparer.OrdinalIgnoreCase)
               || (string.IsNullOrWhiteSpace(schemaName)
                   && selectedTableIds.Contains(schemaLessValue, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Generates Mermaid markdown diagram for viewing in VS Code, GitHub, etc.
    /// </summary>
    public async Task<string> GenerateMermaidDiagram(
        ConnectionSessionModel connection,
        string databaseName,
        List<string> selectedTableIds,
        bool includeExplicitFKs,
        bool includeSuggestedRelationships,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(selectedTableIds);

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new ArgumentException("Database name is required.", nameof(databaseName));
        }

        if (selectedTableIds.Count == 0)
        {
            throw new ArgumentException("At least one table must be selected.", nameof(selectedTableIds));
        }

        // Load table and column metadata
        var allTables = await _schemaDiscoveryService.DiscoverTablesAsync(connection, databaseName, cancellationToken);
        var selectedTables = ParseSelectedTables(allTables, selectedTableIds);

        // Load relationships
        var relationships = await _schemaDiscoveryService.DiscoverRelationshipsAsync(
            connection,
            databaseName,
            cancellationToken);

        // Filter relationships to only those between selected tables
        var relevantRelationships = relationships.Relationships
            .Where(r => IsTableSelected(r.ParentSchema, r.ParentTable, selectedTableIds) &&
                       IsTableSelected(r.ChildSchema, r.ChildTable, selectedTableIds))
            .ToList();

        var explicitFKs = relevantRelationships
            .Where(r => r.Type == RelationshipType.Explicit)
            .ToList();

        var suggestedFKs = relevantRelationships
            .Where(r => r.Type == RelationshipType.Suggested)
            .ToList();

        // Build Mermaid markdown
        var sb = new StringBuilder();

        // Header
        sb.AppendLine($"# Entity-Relationship Diagram: {databaseName}");
        sb.AppendLine();
        sb.AppendLine(connection.ProviderType == DatabaseProviderType.MicrosoftAccess
            ? $"**File:** {Path.GetFileName(connection.ServerName ?? string.Empty)}  "
            : $"**Server:** {connection.ServerName}  ");
        sb.AppendLine($"**Database:** {databaseName}  ");
        sb.AppendLine($"**Generated:** {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC  ");
        sb.AppendLine($"**Tables:** {selectedTables.Count}  ");
        sb.AppendLine($"**Explicit Foreign Keys:** {explicitFKs.Count}  ");
        sb.AppendLine($"**Suggested Relationships:** {suggestedFKs.Count}  ");
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();

        // Mermaid diagram
        sb.AppendLine("## Entity-Relationship Diagram");
        sb.AppendLine();
        sb.AppendLine("```mermaid");
        sb.AppendLine("erDiagram");

        // Generate relationship lines
        if (includeExplicitFKs)
        {
            foreach (var fk in explicitFKs)
            {
                var parentEntity = SanitizeMermaidName(fk.ParentTable);
                var childEntity = SanitizeMermaidName(fk.ChildTable);
                var cardinality = GetMermaidCardinality(fk.Cardinality);
                var label = $"\"{fk.ConstraintName}\"";

                sb.AppendLine($"    {parentEntity} {cardinality} {childEntity} : {label}");
            }
        }

        if (includeSuggestedRelationships)
        {
            foreach (var suggested in suggestedFKs)
            {
                var parentEntity = SanitizeMermaidName(suggested.ParentTable);
                var childEntity = SanitizeMermaidName(suggested.ChildTable);
                var cardinality = GetMermaidCardinality(suggested.Cardinality);
                var label = $"\"suggested ({suggested.ConfidenceDisplay})\"";

                sb.AppendLine($"    {parentEntity} {cardinality} {childEntity} : {label}");
            }
        }

        sb.AppendLine();

        // Generate entity definitions
        foreach (var table in selectedTables)
        {
            // Load columns for this table
            var browserViewModel = await _schemaDiscoveryService.DiscoverColumnBrowserAsync(
                connection,
                databaseName,
                allTables,
                table.SchemaName,
                table.Name,
                cancellationToken);

            var columns = browserViewModel.Columns;
            var entityName = SanitizeMermaidName(table.Name);

            sb.AppendLine($"    {entityName} {{");

            foreach (var column in columns)
            {
                var keyIndicator = "";
                if (column.IsPrimaryKey)
                    keyIndicator = " PK";
                else if (column.IsForeignKey)
                    keyIndicator = " FK";

                var dataType = SanitizeMermaidDataType(column.DataType);
                var columnName = SanitizeMermaidAttributeName(column.Name);
                sb.AppendLine($"        {dataType} {columnName}{keyIndicator}");
            }

            sb.AppendLine("    }");
        }

        sb.AppendLine("```");
        sb.AppendLine();

        // Add relationship details tables
        if (includeExplicitFKs && explicitFKs.Count > 0)
        {
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine("## Explicit Foreign Key Relationships");
            sb.AppendLine();
            sb.AppendLine("| Parent Table | Column | Child Table | Column | Cardinality | Delete Rule | Update Rule |");
            sb.AppendLine("|--------------|--------|-------------|--------|-------------|-------------|-------------|");

            foreach (var fk in explicitFKs)
            {
                var deleteRule = fk.DeleteAction ?? "NO ACTION";
                var updateRule = fk.UpdateAction ?? "NO ACTION";
                sb.AppendLine($"| {fk.ParentTableDisplay} | {fk.ParentColumn} | {fk.ChildTableDisplay} | {fk.ChildColumn} | {fk.Cardinality} | {deleteRule} | {updateRule} |");
            }

            sb.AppendLine();
        }

        if (includeSuggestedRelationships && suggestedFKs.Count > 0)
        {
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine("## Suggested Relationships");
            sb.AppendLine();
            sb.AppendLine("| Parent Table | Column | Child Table | Column | Confidence | Cardinality |");
            sb.AppendLine("|--------------|--------|-------------|--------|------------|-------------|");

            foreach (var suggested in suggestedFKs)
            {
                sb.AppendLine($"| {suggested.ParentTableDisplay} | {suggested.ParentColumn} | {suggested.ChildTableDisplay} | {suggested.ChildColumn} | {suggested.ConfidenceDisplay} | {suggested.Cardinality} |");
            }

            sb.AppendLine();
        }

        // Add legend
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine("## Legend");
        sb.AppendLine();
        sb.AppendLine("### Cardinality Notation");
        sb.AppendLine();
        sb.AppendLine("- `||--o{` One-to-Many (1:N) - One parent has zero or many children");
        sb.AppendLine("- `||--||` One-to-One (1:1) - One parent has exactly one child");
        sb.AppendLine("- `}o--o{` Many-to-Many (N:M) - Many-to-many via junction table");
        sb.AppendLine("- `}o--||` Many-to-One (N:1) - Many children reference one parent");
        sb.AppendLine();
        sb.AppendLine("### Column Markers");
        sb.AppendLine();
        sb.AppendLine("- **PK** = Primary Key");
        sb.AppendLine("- **FK** = Foreign Key");
        sb.AppendLine();
        sb.AppendLine("### Confidence Levels (Suggested Relationships)");
        sb.AppendLine();
        sb.AppendLine("- **High**: Exact table name match (e.g., `CustomerID` → `Customer.CustomerID`)");
        sb.AppendLine("- **Medium**: Partial pattern or ID suffix (e.g., `CustID` → `Customer.CustomerID`)");
        sb.AppendLine("- **Low**: Weak indicators or data type match only");
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine("## Viewing Instructions");
        sb.AppendLine();
        sb.AppendLine("This file uses **Mermaid** syntax for diagrams. To view:");
        sb.AppendLine();
        sb.AppendLine("- **VS Code**: Install \"Markdown Preview Mermaid Support\" extension");
        sb.AppendLine("- **GitHub/GitLab**: Renders automatically in markdown files");
        sb.AppendLine("- **Online**: Paste into [mermaid.live](https://mermaid.live)");
        sb.AppendLine("- **Export**: Use Mermaid CLI to generate PNG/SVG");
        sb.AppendLine();

        return sb.ToString();
    }

    private static string QuoteQualifiedIdentifier(DatabaseProviderType providerType, string schemaName, string objectName)
    {
        if (providerType == DatabaseProviderType.MicrosoftAccess || string.IsNullOrWhiteSpace(schemaName))
        {
            return QuoteIdentifier(providerType, objectName);
        }

        return $"{QuoteIdentifier(providerType, schemaName)}.{QuoteIdentifier(providerType, objectName)}";
    }

    private static string QuoteIdentifier(DatabaseProviderType providerType, string identifier)
    {
        return providerType switch
        {
            DatabaseProviderType.PostgreSql => $"\"{identifier.Replace("\"", "\"\"")}\"",
            DatabaseProviderType.IBMDb2 => $"\"{identifier.Replace("\"", "\"\"")}\"",
            DatabaseProviderType.Oracle => $"\"{identifier.Replace("\"", "\"\"")}\"",
            DatabaseProviderType.MySql => $"`{identifier.Replace("`", "``", StringComparison.Ordinal)}`",
            _ => $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]"
        };
    }

    private static string FormatColumnDataType(DatabaseProviderType providerType, SchemaColumnModel column)
    {
        if (providerType == DatabaseProviderType.MicrosoftAccess)
        {
            return FormatAccessColumnDataType(column);
        }

        if (providerType != DatabaseProviderType.PostgreSql)
        {
            return column.DataType;
        }

        if (column.DataType.Equals("character varying", StringComparison.OrdinalIgnoreCase)
            && column.MaxLength.HasValue)
        {
            return $"varchar({column.MaxLength.Value})";
        }

        if ((column.DataType.Equals("character", StringComparison.OrdinalIgnoreCase)
                || column.DataType.Equals("char", StringComparison.OrdinalIgnoreCase))
            && column.MaxLength.HasValue)
        {
            return $"char({column.MaxLength.Value})";
        }

        if ((column.DataType.Equals("numeric", StringComparison.OrdinalIgnoreCase)
                || column.DataType.Equals("decimal", StringComparison.OrdinalIgnoreCase))
            && column.PrecisionValue.HasValue)
        {
            return column.ScaleValue.HasValue
                ? $"{column.DataType}({column.PrecisionValue.Value},{column.ScaleValue.Value})"
                : $"{column.DataType}({column.PrecisionValue.Value})";
        }

        return column.DataType;
    }

    private static string FormatAccessColumnDataType(SchemaColumnModel column)
    {
        var normalized = column.DataType.Trim().ToLowerInvariant();

        if (normalized is "wchar" or "varchar" or "varwchar" or "char")
        {
            return column.MaxLength.HasValue ? $"TEXT({column.MaxLength.Value})" : "TEXT";
        }

        if (normalized is "bstr" or "longvarchar" or "longvarwchar")
        {
            return "MEMO";
        }

        return normalized switch
        {
            "smallint" => "SHORT",
            "integer" or "long" => "LONG",
            "tinyint" => "BYTE",
            "single" => "SINGLE",
            "double" => "DOUBLE",
            "decimal" or "numeric" => column.PrecisionValue.HasValue
                ? $"DECIMAL({column.PrecisionValue.Value}{(column.ScaleValue.HasValue ? $",{column.ScaleValue.Value}" : string.Empty)})"
                : "DECIMAL",
            "currency" => "CURRENCY",
            "dbdate" or "date" or "dbtime" or "dbtimestamp" => "DATETIME",
            "yesno" or "boolean" => "YESNO",
            "binary" or "varbinary" or "longvarbinary" => "BINARY",
            _ => column.DataType
        };
    }

    private static string FormatIdentity(DatabaseProviderType providerType, SchemaColumnModel column)
    {
        if (!column.IsIdentity)
        {
            return string.Empty;
        }

        return providerType switch
        {
            DatabaseProviderType.PostgreSql => $" GENERATED BY DEFAULT AS IDENTITY (START WITH {column.IdentitySeed ?? 1} INCREMENT BY {column.IdentityIncrement ?? 1})",
            DatabaseProviderType.IBMDb2 => $" GENERATED BY DEFAULT AS IDENTITY (START WITH {column.IdentitySeed ?? 1} INCREMENT BY {column.IdentityIncrement ?? 1})",
            DatabaseProviderType.Oracle => $" GENERATED BY DEFAULT AS IDENTITY (START WITH {column.IdentitySeed ?? 1} INCREMENT BY {column.IdentityIncrement ?? 1})",
            DatabaseProviderType.MySql => " AUTO_INCREMENT",
            _ => $" IDENTITY({column.IdentitySeed ?? 1},{column.IdentityIncrement ?? 1})"
        };
    }

    /// <summary>
    /// Sanitizes table/column names for Mermaid entity names (no special chars, spaces).
    /// </summary>
    private static string SanitizeMermaidName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Unknown";

        // Replace spaces and special characters with underscores
        var sanitized = new StringBuilder();
        foreach (var c in name)
        {
            if (char.IsLetterOrDigit(c))
                sanitized.Append(c);
            else if (c == '_')
                sanitized.Append(c);
            else
                sanitized.Append('_');
        }

        return sanitized.ToString();
    }

    /// <summary>
    /// Sanitizes data type names for Mermaid (lowercase, simplified).
    /// </summary>
    private static string SanitizeMermaidDataType(string dataType)
    {
        if (string.IsNullOrWhiteSpace(dataType))
        {
            return "unknown";
        }

        var normalized = dataType.Trim().ToLowerInvariant()
            .Replace("timestamp without time zone", "timestamp")
            .Replace("timestamp with time zone", "timestamptz")
            .Replace("double precision", "double")
            .Replace("character varying", "string")
            .Replace("character", "char")
            .Replace("nvarchar", "string")
            .Replace("varchar", "string")
            .Replace("nchar", "string")
            .Replace("char", "string")
            .Replace("bigint", "long")
            .Replace("datetime2", "datetime")
            .Replace("bit", "bool")
            .Replace("tinyint", "byte")
            .Replace("smallint", "short")
            .Replace("numeric", "decimal")
            .Replace("money", "decimal")
            .Replace("smallmoney", "decimal")
            .Replace("boolean", "bool");

        return SanitizeMermaidAttributeName(normalized);
    }

    private static string SanitizeMermaidAttributeName(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "unknown";
        }

        var sanitized = new StringBuilder(value.Length);
        foreach (var character in value.Trim())
        {
            sanitized.Append(char.IsLetterOrDigit(character) || character == '_'
                ? character
                : '_');
        }

        var result = sanitized.ToString().Trim('_');
        return string.IsNullOrWhiteSpace(result) ? "unknown" : result;
    }

    /// <summary>
    /// Converts cardinality description to Mermaid notation.
    /// Note: The cardinality from the database is from the child's perspective (Many-to-One),
    /// but Mermaid notation is written as Parent {cardinality} Child, so we need to flip it.
    /// </summary>
    private static string GetMermaidCardinality(string cardinality)
    {
        if (string.IsNullOrWhiteSpace(cardinality))
            return "||--o{"; // Default to one-to-many (parent to child)

        var normalized = cardinality.ToLowerInvariant().Replace(" ", "").Replace("-", "");

        return normalized switch
        {
            "onetoone" or "1:1" or "11" => "||--||",      // One-to-one
            "onetomany" or "1:n" or "1:many" => "||--o{", // One-to-many (parent perspective)
            "manytoone" or "n:1" or "many:1" => "||--o{", // Many-to-one (child perspective) → flip to one-to-many for Mermaid
            "manytomany" or "n:m" or "n:n" or "many:many" => "}o--o{", // Many-to-many
            _ => "||--o{" // Default to one-to-many
        };
    }
}
