using DatabaseProfiler.App.Models;

namespace DatabaseProfiler.App.Services.Connections;

public sealed class SavedConnectionProfile
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required DateTimeOffset CreatedOnUtc { get; init; }

    public required DateTimeOffset UpdatedOnUtc { get; init; }
}

public sealed class SavedConnectionPayload
{
    public required DatabaseProviderType ProviderType { get; init; }

    public required AuthenticationMethod AuthenticationMethod { get; init; }

    public required string ServerName { get; init; }

    public string? UserName { get; init; }

    public string? Password { get; init; }
}
