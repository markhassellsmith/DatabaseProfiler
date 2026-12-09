using DatabaseProfiler.App.Services.Connections;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public interface IDatabaseMetadataProviderResolver
{
    IDatabaseMetadataProvider Resolve(ConnectionSessionModel connection);
}
