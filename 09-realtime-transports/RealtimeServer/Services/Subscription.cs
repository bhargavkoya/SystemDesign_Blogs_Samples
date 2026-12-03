using System.Threading.Channels;
using RealtimeServer.Models;

namespace RealtimeServer.Services;

// One connected client's queue. The hub writes, the connection's request thread reads.
public sealed class Subscription : IDisposable
{
    private readonly EventHub _hub;
    private readonly Channel<FeedEvent> _queue;
    private volatile SubscriptionEnd _endReason;

    internal Subscription(EventHub hub, int capacity)
    {
        _hub = hub;
        _queue = Channel.CreateBounded<FeedEvent>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait, // we use TryWrite, so "full" is observable instead of silently dropping
        });
    }

    public ChannelReader<FeedEvent> Reader => _queue.Reader;

    public SubscriptionEnd EndReason => _endReason;

    internal bool TryEnqueue(FeedEvent ev) => _queue.Writer.TryWrite(ev);

    internal void Close(SubscriptionEnd reason)
    {
        _endReason = reason;
        _queue.Writer.TryComplete();
    }

    public void Dispose() => _hub.Remove(this);
}
