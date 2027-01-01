using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Platforms.Windows.UWP.Handlers;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class CollectionUpdateQueueTests
{
    [Fact]
    public void Enqueue_PendingBackgroundUpdate_PreservesOrderWithUiUpdate()
    {
        var dispatcher = new FakeDispatcher { IsDispatchRequired = true };
        var queue = new CollectionUpdateQueue();
        var applied = new List<int>();
        queue.Enqueue(dispatcher, () => applied.Add(1));
        dispatcher.IsDispatchRequired = false;
        queue.Enqueue(dispatcher, () => applied.Add(2));
        Assert.Empty(applied);
        dispatcher.Run();
        Assert.Equal([1, 2], applied);
    }

    [Fact]
    public void Enqueue_DispatchRejected_ClearsQueueAndReportsError()
    {
        var dispatcher = new FakeDispatcher { IsDispatchRequired = true, Reject = true };
        var queue = new CollectionUpdateQueue();
        var applied = new List<int>();
        Assert.Throws<InvalidOperationException>(() => queue.Enqueue(dispatcher, () => applied.Add(1)));
        dispatcher.Reject = false;
        queue.Enqueue(dispatcher, () => applied.Add(2));
        dispatcher.Run();
        Assert.Equal([2], applied);
    }

    [Fact]
    public void Enqueue_CallbackThrows_ClearsPendingUpdatesAndCanBeReused()
    {
        var dispatcher = new FakeDispatcher { IsDispatchRequired = true };
        var queue = new CollectionUpdateQueue();
        var applied = new List<int>();
        queue.Enqueue(dispatcher, () => throw new InvalidOperationException("Failed update"));
        queue.Enqueue(dispatcher, () => applied.Add(1));
        Assert.Throws<InvalidOperationException>(dispatcher.Run);
        queue.Enqueue(dispatcher, () => applied.Add(2));
        dispatcher.Run();
        Assert.Equal([2], applied);
    }

    [Fact]
    public void Enqueue_ReentrantUpdate_RunsAfterPendingUpdates()
    {
        var dispatcher = new FakeDispatcher { IsDispatchRequired = true };
        var queue = new CollectionUpdateQueue();
        var applied = new List<int>();
        queue.Enqueue(dispatcher, () =>
        {
            applied.Add(1);
            queue.Enqueue(dispatcher, () => applied.Add(3));
        });
        queue.Enqueue(dispatcher, () => applied.Add(2));
        dispatcher.Run();
        Assert.Equal([1, 2, 3], applied);
    }

    sealed class FakeDispatcher : IDispatcher
    {
        Action? _action;
        public bool IsDispatchRequired { get; set; }
        public bool Reject { get; set; }
        public bool Dispatch(Action action)
        {
            if (Reject)
                return false;
            _action = action;
            return true;
        }
        public bool DispatchDelayed(TimeSpan delay, Action action) => throw new NotSupportedException();
        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
        public void Run()
        {
            var action = _action ?? throw new InvalidOperationException("No queued action.");
            _action = null;
            action();
        }
    }
}
