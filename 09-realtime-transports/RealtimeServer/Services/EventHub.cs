using Microsoft.Extensions.Options;
using RealtimeServer.Models;
using RealtimeServer.Options;

namespace RealtimeServer.Services;

public sealed class EventHub(IOptions<RealtimeOptions> options)
{
    private readonly RealtimeOptions _options = options.Value;
    private readonly object _gate = new();
    private readonly FeedEvent?[] _ring = new FeedEvent?[options.Value.ReplayBufferSize];
    private readonly List<Subscription> _subscribers = [];
    private long _lastId; // id of the newest event, 0 = nothing published yet

    public long LastId
    {
        get { lock (_gate) { return _lastId; } }
    }

    public int SubscriberCount
    {
        get { lock (_gate) { return _subscribers.Count; } }
    }

    public FeedEvent Publish(string payload)
    {
        lock (_gate)
        {
            var ev = new FeedEvent(++_lastId, DateTimeOffset.UtcNow, payload);
            _ring[SlotFor(ev.Id)] = ev;

            for (var i = _subscribers.Count - 1; i >= 0; i--)
            {
                if (_subscribers[i].TryEnqueue(ev))
                {
                    continue;
                }

                // Decision: a client that cannot keep up is disconnected, never buffered without limit
                // and never silently skipped. It reconnects and resumes from its last id.
                _subscribers[i].Close(SubscriptionEnd.SlowConsumer);
                _subscribers.RemoveAt(i);
            }

            return ev;
        }
    }

    // Decision: register the subscriber and snapshot the replay inside the SAME lock.
    // Replay first and subscribe second loses events published in between.
    // Subscribe first and replay second delivers them twice.
    public Subscription Subscribe(long afterId, out Replay replay)
    {
        lock (_gate)
        {
            var oldest = _lastId == 0 ? 0 : Math.Max(1, _lastId - _ring.Length + 1);

            // afterId == 0 means "from now". Otherwise the cursor must sit inside what we still hold.
            // A cursor ahead of _lastId comes from a previous server run (ids restarted at 1).
            var gap = afterId > 0 && (afterId > _lastId || afterId < oldest - 1);

            var missed = new List<FeedEvent>();
            if (afterId > 0 && !gap)
            {
                for (var id = afterId + 1; id <= _lastId; id++)
                {
                    missed.Add(_ring[SlotFor(id)]!);
                }
            }

            var subscription = new Subscription(this, _options.SubscriberQueueSize);
            _subscribers.Add(subscription);
            replay = new Replay(missed, gap, _lastId);
            return subscription;
        }
    }

    // Simulates the incident: every connection ends at the same instant.
    public int DropAll()
    {
        lock (_gate)
        {
            var count = _subscribers.Count;
            foreach (var subscriber in _subscribers)
            {
                subscriber.Close(SubscriptionEnd.ServerDrop);
            }

            _subscribers.Clear();
            return count;
        }
    }

    internal void Remove(Subscription subscription)
    {
        lock (_gate)
        {
            _subscribers.Remove(subscription);
        }
    }

    private int SlotFor(long id) => (int)((id - 1) % _ring.Length);
}
