using System.Collections.Concurrent;

namespace MainframeHarness.Ui;

/// <summary>
/// Runs background work and brings its results back to the engine's main thread, where RmlUi may be touched.
/// <see cref="Drain"/> is called once per frame.
/// </summary>
internal sealed class UiThread
{
    private readonly ConcurrentQueue<Action> _queue = new();
    private int _busy;

    public Action<string>? OnError { get; set; }

    /// <summary>Background tasks in flight (the status bar shows a spinner text while any run).</summary>
    public int Busy => Volatile.Read(ref _busy);

    public void Post(Action action)
    {
        _queue.Enqueue(action);
        Core.UiWake.Request();
    }

    public void Run<T>(Func<Task<T>> work, Action<T> done)
    {
        Interlocked.Increment(ref _busy);
        Task.Run(async () =>
        {
            try
            {
                var result = await work().ConfigureAwait(false);
                _queue.Enqueue(() => done(result));
            }
            catch (Exception e)
            {
                _queue.Enqueue(() => OnError?.Invoke(e.Message));
            }
            finally
            {
                Interlocked.Decrement(ref _busy);
                Core.UiWake.Request(); // after the decrement: the frame it wakes sees Busy fall ("Working…" clears)
            }
        });
    }

    public void Run(Func<Task> work, Action? done = null) => Run(async () => { await work().ConfigureAwait(false); return 0; }, _ => done?.Invoke());

    public int Drain()
    {
        var n = 0;
        while (n < 200 && _queue.TryDequeue(out var action))
        {
            action();
            n++;
        }

        return n;
    }
}
