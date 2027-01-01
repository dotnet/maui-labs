using Microsoft.Maui.Dispatching;
using DispatcherQueue = global::Windows.System.DispatcherQueue;
using DispatcherQueueTimer = global::Windows.System.DispatcherQueueTimer;

namespace Microsoft.Maui.Platforms.Windows.UWP;

public class UWPDispatcherProvider : IDispatcherProvider
{
    [ThreadStatic]
    static UWPDispatcher? s_dispatcher;

    public IDispatcher? GetForCurrentThread()
    {
        if (s_dispatcher is null && DispatcherQueue.GetForCurrentThread() is { } queue)
            s_dispatcher = new UWPDispatcher(queue);

        return s_dispatcher;
    }
}

public class UWPDispatcher : IDispatcher
{
    readonly DispatcherQueue _queue;
    readonly int _threadId = Environment.CurrentManagedThreadId;

    internal UWPDispatcher(DispatcherQueue queue) => _queue = queue;

    public bool IsDispatchRequired => Environment.CurrentManagedThreadId != _threadId;

    public bool Dispatch(Action action) => _queue.TryEnqueue(() => action());

    public bool DispatchDelayed(TimeSpan delay, Action action)
    {
        var timer = CreateTimer();
        timer.Interval = delay;
        timer.IsRepeating = false;
        timer.Tick += (_, _) => action();
        timer.Start();
        return true;
    }

    public IDispatcherTimer CreateTimer() => new UWPDispatcherTimer(_queue.CreateTimer());
}

sealed class UWPDispatcherTimer : IDispatcherTimer
{
    readonly DispatcherQueueTimer _timer;

    public UWPDispatcherTimer(DispatcherQueueTimer timer)
    {
        _timer = timer;
        _timer.Tick += (_, _) => Tick?.Invoke(this, EventArgs.Empty);
    }

    public TimeSpan Interval
    {
        get => _timer.Interval;
        set => _timer.Interval = value;
    }

    public bool IsRepeating
    {
        get => _timer.IsRepeating;
        set => _timer.IsRepeating = value;
    }

    public bool IsRunning => _timer.IsRunning;

    public event EventHandler? Tick;

    public void Start() => _timer.Start();

    public void Stop() => _timer.Stop();
}
