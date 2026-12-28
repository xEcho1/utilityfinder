using System.Collections.Concurrent;

namespace UtilityFinder.Util;

/// <summary>
/// Synchronization context that runs await continuations on the game thread (drained every tick).
/// Engine calls must only happen on the game thread; with this context installed, "await" inside
/// the search always resumes there, even if the awaited task completed elsewhere.
/// </summary>
public sealed class GameThreadContext : SynchronizationContext
{
    private readonly ConcurrentQueue<(SendOrPostCallback cb, object? state)> _queue = new();

    public override void Post(SendOrPostCallback d, object? state) => _queue.Enqueue((d, state));

    public override void Send(SendOrPostCallback d, object? state) => d(state);

    public override SynchronizationContext CreateCopy() => this;

    public void Install() => SetSynchronizationContext(this);

    /// <summary>Run queued continuations. Bounded so a long chain can't stall a tick forever.</summary>
    public void Drain(Action<Exception> onError, int max = 5000)
    {
        Install();
        for (int i = 0; i < max && _queue.TryDequeue(out var item); i++)
        {
            try { item.cb(item.state); }
            catch (Exception ex) { onError(ex); }
        }
    }
}
