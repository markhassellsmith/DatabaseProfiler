namespace DatabaseProfiler.App.Services.Settings;

public interface IUserSettingsStore
{
    UserSettingsModel Load(string userScopeId);

    void Save(string userScopeId, UserSettingsModel settings);
}
