using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using DatabaseProfiler.App.Models;
using Microsoft.CSharp.RuntimeBinder;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class MicrosoftAccessDaoCatalog
{
    private const int AttachedTableAttribute = 0x40000000;
    private static readonly ConcurrentDictionary<string, string> DefinitionCache = new(StringComparer.OrdinalIgnoreCase);

    public static DaoCatalogResult DiscoverObjects(string filePath)
    {
        return WithDatabase(filePath, database => new DaoCatalogResult(
            LoadContainerObjects(database, "Forms"),
            LoadContainerObjects(database, "Reports"),
            LoadContainerObjects(database, "Scripts"),
            LoadContainerObjects(database, "Modules"),
            LoadQueryObjects(database),
            LoadLinkedTableObjects(database)));
    }

    public static IReadOnlyDictionary<string, string> GetDefinitionTexts(
        string filePath,
        IReadOnlyCollection<(string ObjectType, string ObjectName)> objects,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows() || objects.Count == 0)
        {
            return result;
        }

        foreach (var item in objects)
        {
            if (TryGetCachedDefinition(filePath, item.ObjectType, item.ObjectName, out var cached))
            {
                result[BuildDefinitionCacheKey(filePath, item.ObjectType, item.ObjectName)] = cached!;
            }
        }

        var uncachedObjects = objects
            .Where(item => !TryGetCachedDefinition(filePath, item.ObjectType, item.ObjectName, out _))
            .Distinct()
            .ToArray();

        if (uncachedObjects.Length == 0)
        {
            return result;
        }

        dynamic? accessApplication = null;
        try
        {
            var applicationType = Type.GetTypeFromProgID("Access.Application", throwOnError: false);
            if (applicationType is null)
            {
                return result;
            }

            accessApplication = Activator.CreateInstance(applicationType);
            if (accessApplication is null)
            {
                return result;
            }

            accessApplication.OpenCurrentDatabase(filePath, false);

            foreach (var item in uncachedObjects)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var accessType = item.ObjectType.Trim().ToLowerInvariant() switch
                {
                    "form" => 2,
                    "report" => 3,
                    "macro" => 4,
                    "module" => 5,
                    "query" => 1,
                    _ => 0
                };

                if (accessType == 0)
                {
                    continue;
                }

                var outputPath = Path.Combine(Path.GetTempPath(), $"DatabaseProfiler-Access-{Guid.NewGuid():N}.txt");
                try
                {
                    accessApplication.SaveAsText(accessType, item.ObjectName, outputPath);
                    if (!File.Exists(outputPath))
                    {
                        continue;
                    }

                    var definition = File.ReadAllText(outputPath);
                    if (string.IsNullOrWhiteSpace(definition))
                    {
                        continue;
                    }

                    var key = BuildDefinitionCacheKey(filePath, item.ObjectType, item.ObjectName);
                    DefinitionCache[key] = definition;
                    result[key] = definition;
                }
                catch (COMException)
                {
                }
                catch (IOException)
                {
                }
                finally
                {
                    if (File.Exists(outputPath))
                    {
                        try
                        {
                            File.Delete(outputPath);
                        }
                        catch (IOException)
                        {
                        }
                        catch (UnauthorizedAccessException)
                        {
                        }
                    }
                }
            }
        }
        catch (COMException)
        {
        }
        catch (RuntimeBinderException)
        {
        }
        finally
        {
            if (accessApplication is not null)
            {
                try
                {
                    accessApplication.CloseCurrentDatabase();
                }
                catch (COMException)
                {
                }
                catch (RuntimeBinderException)
                {
                }

                try
                {
                    accessApplication.Quit();
                }
                catch (COMException)
                {
                }
                catch (RuntimeBinderException)
                {
                }

                ReleaseComObject(accessApplication);
            }
        }

        return result;
    }

    private static bool TryGetCachedDefinition(string filePath, string objectType, string objectName, out string? definition)
    {
        return DefinitionCache.TryGetValue(BuildDefinitionCacheKey(filePath, objectType, objectName), out definition);
    }

    private static string BuildDefinitionCacheKey(string filePath, string objectType, string objectName)
    {
        return $"{Path.GetFullPath(filePath)}|{objectType.Trim().ToUpperInvariant()}|{objectName.Trim()}";
    }

    public static string? GetDefinitionText(string filePath, string objectType, string objectName)
    {
        if (TryGetCachedDefinition(filePath, objectType, objectName, out var cached))
        {
            return cached;
        }

        var singleResult = GetDefinitionTexts(filePath, [(objectType, objectName)], CancellationToken.None);
        var key = BuildDefinitionCacheKey(filePath, objectType, objectName);
        return singleResult.TryGetValue(key, out var definition) ? definition : null;

    }

    public static IReadOnlyDictionary<string, string> GetQuerySqls(
        string filePath,
        IReadOnlyCollection<string> queryNames,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows() || queryNames.Count == 0)
        {
            return result;
        }

        foreach (var queryName in queryNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryGetCachedDefinition(filePath, "Query", queryName, out var cached) && cached is not null)
            {
                result[BuildDefinitionCacheKey(filePath, "Query", queryName)] = cached;
            }
        }

        var uncachedNames = queryNames
            .Where(name => !TryGetCachedDefinition(filePath, "Query", name, out _))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (uncachedNames.Length == 0)
        {
            return result;
        }

        try
        {
            return WithDatabase(filePath, database =>
            {
                dynamic queryDefs = database.QueryDefs;
                try
                {
                    foreach (var queryName in uncachedNames)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            dynamic queryDef = queryDefs[queryName];
                            try
                            {
                                var sql = Convert.ToString(queryDef.SQL)?.Trim();
                                if (!string.IsNullOrWhiteSpace(sql))
                                {
                                    var key = BuildDefinitionCacheKey(filePath, "Query", queryName);
                                    DefinitionCache[key] = sql;
                                    result[key] = sql;
                                }
                            }
                            finally
                            {
                                ReleaseComObject(queryDef);
                            }
                        }
                        catch (COMException)
                        {
                        }
                        catch (RuntimeBinderException)
                        {
                        }
                    }
                }
                finally
                {
                    ReleaseComObject(queryDefs);
                }

                return result;
            });
        }
        catch (InvalidOperationException)
        {
            return result;
        }
    }

    public static string? GetQuerySql(string filePath, string queryName)
    {
        if (TryGetCachedDefinition(filePath, "Query", queryName, out var cached))
        {
            return cached;
        }

        return WithDatabase(filePath, database =>
        {
            try
            {
                dynamic queryDefs = database.QueryDefs;
                dynamic queryDef = queryDefs[queryName];
                try
                {
                    var sql = Convert.ToString(queryDef.SQL)?.Trim();
                    if (!string.IsNullOrWhiteSpace(sql))
                    {
                        DefinitionCache[BuildDefinitionCacheKey(filePath, "Query", queryName)] = sql;
                    }
                    return sql;
                }
                finally
                {
                    ReleaseComObject(queryDef);
                    ReleaseComObject(queryDefs);
                }
            }
            catch (COMException)
            {
                return null;
            }
            catch (RuntimeBinderException)
            {
                return null;
            }
        });
    }

    public static DaoObjectMetadata? GetObjectMetadata(string filePath, string containerName, string objectName)
    {
        return WithDatabase(filePath, database =>
        {
            try
            {
                dynamic container = database.Containers[containerName];
                dynamic document = container.Documents[objectName];
                try
                {
                    return new DaoObjectMetadata(
                        ReadNullableDateTime(document, "DateCreated"),
                        ReadNullableDateTime(document, "LastUpdated"));
                }
                finally
                {
                    ReleaseComObject(document);
                    ReleaseComObject(container);
                }
            }
            catch (COMException)
            {
                return null;
            }
            catch (RuntimeBinderException)
            {
                return null;
            }
        });
    }

    private static T WithDatabase<T>(string filePath, Func<dynamic, T> action)
    {
        if (!OperatingSystem.IsWindows())
        {
            return default!;
        }

        dynamic? engine = null;
        dynamic? database = null;
        try
        {
            var engineType = Type.GetTypeFromProgID("DAO.DBEngine.120", throwOnError: true)
                ?? throw new InvalidOperationException("DAO.DBEngine.120 is unavailable.");
            engine = Activator.CreateInstance(engineType)
                ?? throw new InvalidOperationException("Could not create DAO.DBEngine.120.");
            database = engine.OpenDatabase(filePath, false, true);
            return action(database!);
        }
        catch (COMException ex)
        {
            throw new InvalidOperationException("Access DAO catalog discovery failed. Verify that Microsoft Access Database Engine is installed and the file is readable.", ex);
        }
        finally
        {
            if (database is not null)
            {
                try
                {
                    database.Close();
                }
                catch
                {
                }

                ReleaseComObject(database);
            }

            ReleaseComObject(engine);
        }
    }

    private static IReadOnlyList<SchemaObjectEntryModel> LoadContainerObjects(dynamic database, string containerName)
    {
        dynamic? container = null;
        try
        {
            container = database.Containers[containerName];
            dynamic documents = container.Documents;
            var names = new List<string>();
            try
            {
                foreach (dynamic document in documents)
                {
                    try
                    {
                        var name = Convert.ToString(document.Name)?.Trim();
                        if (IsUserAccessObjectName(name))
                        {
                            names.Add(name!);
                        }
                    }
                    finally
                    {
                        ReleaseComObject(document);
                    }
                }
            }
            finally
            {
                ReleaseComObject(documents);
            }

            return names
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Select(name => new SchemaObjectEntryModel
                {
                    Name = name,
                    SchemaName = string.Empty,
                    ScriptAvailable = true
                })
                .ToArray();
        }
        catch (COMException)
        {
            return [];
        }
        catch (RuntimeBinderException)
        {
            return [];
        }
        finally
        {
            ReleaseComObject(container);
        }
    }

    private static IReadOnlyList<SchemaObjectEntryModel> LoadQueryObjects(dynamic database)
    {
        dynamic? queryDefs = null;
        try
        {
            queryDefs = database.QueryDefs;
            var names = new List<string>();
            foreach (dynamic queryDef in queryDefs)
            {
                try
                {
                    var name = Convert.ToString(queryDef.Name)?.Trim();
                    if (IsUserAccessObjectName(name))
                    {
                        names.Add(name!);
                    }
                }
                finally
                {
                    ReleaseComObject(queryDef);
                }
            }

            return names
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Select(name => new SchemaObjectEntryModel
                {
                    Name = name,
                    SchemaName = string.Empty,
                    ScriptAvailable = true
                })
                .ToArray();
        }
        catch (COMException)
        {
            return [];
        }
        catch (RuntimeBinderException)
        {
            return [];
        }
        finally
        {
            ReleaseComObject(queryDefs);
        }
    }

    private static IReadOnlyDictionary<string, DaoTableMetadata> LoadLinkedTableObjects(dynamic database)
    {
        dynamic? tableDefs = null;
        try
        {
            tableDefs = database.TableDefs;
            var tables = new Dictionary<string, DaoTableMetadata>(StringComparer.OrdinalIgnoreCase);
            foreach (dynamic tableDef in tableDefs)
            {
                try
                {
                    var name = Convert.ToString(tableDef.Name)?.Trim();
                    if (!IsUserAccessObjectName(name))
                    {
                        continue;
                    }

                    var attributes = Convert.ToInt64(tableDef.Attributes, System.Globalization.CultureInfo.InvariantCulture);
                    var isLinked = (attributes & AttachedTableAttribute) != 0;
                    tables[name!] = new DaoTableMetadata(
                        isLinked,
                        isLinked ? Convert.ToString(tableDef.SourceTableName)?.Trim() : null,
                        isLinked ? Convert.ToString(tableDef.Connect)?.Trim() : null);
                }
                finally
                {
                    ReleaseComObject(tableDef);
                }
            }

            return tables;
        }
        catch (COMException)
        {
            return new Dictionary<string, DaoTableMetadata>(StringComparer.OrdinalIgnoreCase);
        }
        catch (RuntimeBinderException)
        {
            return new Dictionary<string, DaoTableMetadata>(StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            ReleaseComObject(tableDefs);
        }
    }

    private static DateTime? ReadNullableDateTime(dynamic item, string propertyName)
    {
        try
        {
            return propertyName switch
            {
                "DateCreated" => Convert.ToDateTime(item.DateCreated, System.Globalization.CultureInfo.InvariantCulture),
                "LastUpdated" => Convert.ToDateTime(item.LastUpdated, System.Globalization.CultureInfo.InvariantCulture),
                _ => null
            };
        }
        catch (COMException)
        {
            return null;
        }
        catch (RuntimeBinderException)
        {
            return null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static bool IsUserAccessObjectName(string? name)
    {
        return !string.IsNullOrWhiteSpace(name)
               && !name.StartsWith("MSys", StringComparison.OrdinalIgnoreCase)
               && !name.StartsWith("~", StringComparison.Ordinal)
               && !name.StartsWith("USys", StringComparison.OrdinalIgnoreCase);
    }

    private static void ReleaseComObject(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
        {
            Marshal.ReleaseComObject(value);
        }
    }

    internal sealed record DaoCatalogResult(
        IReadOnlyList<SchemaObjectEntryModel> Forms,
        IReadOnlyList<SchemaObjectEntryModel> Reports,
        IReadOnlyList<SchemaObjectEntryModel> Macros,
        IReadOnlyList<SchemaObjectEntryModel> Modules,
        IReadOnlyList<SchemaObjectEntryModel> Queries,
        IReadOnlyDictionary<string, DaoTableMetadata> Tables);

    internal sealed record DaoTableMetadata(bool IsLinked, string? SourceTableName, string? ConnectionString);

    internal sealed record DaoObjectMetadata(DateTime? DateCreated, DateTime? LastUpdated);
}
