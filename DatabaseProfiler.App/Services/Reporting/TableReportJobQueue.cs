using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace DatabaseProfiler.App.Services.Reporting;

public interface ITableReportJobQueue
{
    ValueTask QueueAsync(TableReportJobRequest request, CancellationToken cancellationToken);

    ValueTask<TableReportJobRequest> DequeueAsync(CancellationToken cancellationToken);
}

public sealed class TableReportJobQueue : ITableReportJobQueue
{
    private readonly Channel<TableReportJobRequest> _queue;

    public TableReportJobQueue(IOptions<ExportRobustnessOptions> options)
    {
        var capacity = Math.Max(1, options.Value.MaxQueuedTableReports);
        _queue = Channel.CreateBounded<TableReportJobRequest>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
            FullMode = BoundedChannelFullMode.Wait
        });
    }

    public ValueTask QueueAsync(TableReportJobRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _queue.Writer.WriteAsync(request, cancellationToken);
    }

    public ValueTask<TableReportJobRequest> DequeueAsync(CancellationToken cancellationToken)
    {
        return _queue.Reader.ReadAsync(cancellationToken);
    }
}