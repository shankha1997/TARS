using System.Threading.Channels;
using Tars.Api.Models;

namespace Tars.Api.Workers;

public sealed class TicketJobQueue
{
    private readonly Channel<TicketJob> _channel =
        Channel.CreateBounded<TicketJob>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

    public ValueTask EnqueueAsync(TicketJob job, CancellationToken ct = default) => _channel.Writer.WriteAsync(job, ct);
    public IAsyncEnumerable<TicketJob> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}
