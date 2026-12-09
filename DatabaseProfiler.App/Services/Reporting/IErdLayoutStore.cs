namespace DatabaseProfiler.App.Services.Reporting;

public interface IErdLayoutStore
{
    ErdLayoutState? Load(string userScopeId, string provider, string database, string schemaScopeKey);

    void Save(string userScopeId, string provider, string database, string schemaScopeKey, ErdLayoutState state);

    bool Delete(string userScopeId, string provider, string database, string schemaScopeKey);
}
