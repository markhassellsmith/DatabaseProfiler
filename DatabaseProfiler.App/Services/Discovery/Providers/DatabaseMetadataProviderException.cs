namespace DatabaseProfiler.App.Services.Discovery.Providers;

public sealed class DatabaseMetadataProviderException : Exception
{
    public DatabaseMetadataProviderException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
