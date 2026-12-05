namespace DatabaseProfiler.App.Services.Connections;

public interface ISavedConnectionStore
{
    IReadOnlyList<SavedConnectionProfile> ListProfiles(string userScopeId);

    SavedConnectionPayload LoadPayload(string userScopeId, string profileId);

    SavedConnectionProfile SaveNewProfile(string userScopeId, string name, SavedConnectionPayload payload);

    SavedConnectionProfile UpdateProfile(string userScopeId, string profileId, string name, SavedConnectionPayload payload);

    void DeleteProfile(string userScopeId, string profileId);
}
