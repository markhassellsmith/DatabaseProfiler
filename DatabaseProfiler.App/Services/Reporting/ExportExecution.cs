namespace DatabaseProfiler.App.Services.Reporting;

public static class ExportExecution
{
    public static CancellationTokenSource CreateLinkedTimeout(CancellationToken requestToken, TimeSpan timeout)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(requestToken);
        source.CancelAfter(timeout > TimeSpan.Zero ? timeout : TimeSpan.FromMinutes(10));
        return source;
    }
}
