using System.Collections.Concurrent;

namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class DialogQueueTests
{
    [Fact]
    public async Task Enqueue_WithoutSynchronizationContext_ShowsDialogsOnDispatcherInOrder()
    {
        using var dispatcher = new TestDispatcher();
        var queue = new DialogQueue();
        var close = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstOpened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondOpened = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = NewResult();
        var second = NewResult();

        _ = queue.Enqueue(dispatcher.Dispatch, () =>
        {
            Assert.True(dispatcher.IsDispatcherThread);
            Assert.Null(SynchronizationContext.Current);
            firstOpened.SetResult();
            return close.Task;
        }, first);
        var last = queue.Enqueue(dispatcher.Dispatch, () =>
        {
            secondOpened.SetResult(Environment.CurrentManagedThreadId);
            return Task.FromResult(2);
        }, second);

        await firstOpened.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(secondOpened.Task.IsCompleted);
        close.SetResult(1);
        await last.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(dispatcher.ThreadId, await secondOpened.Task);
        Assert.Equal(1, await first.Task);
        Assert.Equal(2, await second.Task);
    }

    [Fact]
    public async Task Enqueue_ReentrantRequest_WaitsForCurrentDialog()
    {
        using var dispatcher = new TestDispatcher();
        var queue = new DialogQueue();
        var close = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = NewResult();
        var second = NewResult();

        var last = queue.Enqueue(dispatcher.Dispatch, () =>
        {
            _ = queue.Enqueue(dispatcher.Dispatch, () => Task.FromResult(2), second);
            opened.SetResult();
            return close.Task;
        }, first);

        await opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(second.Task.IsCompleted);
        close.SetResult(1);
        await last.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, await second.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Enqueue_WhenDispatchRejected_FaultsAndAllowsNextRequest()
    {
        using var dispatcher = new TestDispatcher();
        var queue = new DialogQueue();
        var failed = NewResult();
        var next = NewResult();

        _ = queue.Enqueue(_ => false, () => Task.FromResult(0), failed);
        await queue.Enqueue(dispatcher.Dispatch, () => Task.FromResult(1), next).WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.ThrowsAsync<InvalidOperationException>(() => failed.Task);
        Assert.Equal(1, await next.Task);
    }

    [Fact]
    public async Task Enqueue_WhenResultDispatchRejected_FaultsAndAllowsNextRequest()
    {
        using var dispatcher = new TestDispatcher();
        var queue = new DialogQueue();
        var failed = NewResult();
        var next = NewResult();
        var dispatches = 0;
        bool RejectResult(Action action) =>
            Interlocked.Increment(ref dispatches) == 1 && dispatcher.Dispatch(action);

        _ = queue.Enqueue(RejectResult, () => Task.FromResult(0), failed);
        await queue.Enqueue(dispatcher.Dispatch, () => Task.FromResult(1), next).WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.ThrowsAsync<InvalidOperationException>(() => failed.Task);
        Assert.Equal(1, await next.Task);
    }

    [Fact]
    public async Task Enqueue_WhenDialogFails_FaultsAndAllowsNextRequest()
    {
        using var dispatcher = new TestDispatcher();
        var queue = new DialogQueue();
        var failed = NewResult();
        var next = NewResult();

        _ = queue.Enqueue<int>(dispatcher.Dispatch, () => throw new InvalidOperationException("no window"), failed);
        await queue.Enqueue(dispatcher.Dispatch, () => Task.FromResult(1), next).WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.ThrowsAsync<InvalidOperationException>(() => failed.Task);
        Assert.Equal(1, await next.Task);
    }

    [Fact]
    public async Task Enqueue_WhenDialogFailsAsynchronously_FaultsAndAllowsNextRequest()
    {
        using var dispatcher = new TestDispatcher();
        var queue = new DialogQueue();
        var dialog = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var failed = NewResult();
        var next = NewResult();

        _ = queue.Enqueue(dispatcher.Dispatch, () => dialog.Task, failed);
        var last = queue.Enqueue(dispatcher.Dispatch, () => Task.FromResult(1), next);
        dialog.SetException(new InvalidOperationException("dialog failed"));
        await last.WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.ThrowsAsync<InvalidOperationException>(() => failed.Task);
        Assert.Equal(1, await next.Task);
    }

    [Fact]
    public async Task Enqueue_ResultContinuationRunsOnDispatcher()
    {
        using var dispatcher = new TestDispatcher();
        var queue = new DialogQueue();
        var result = new TaskCompletionSource<int>();
        var continuation = result.Task.ContinueWith(_ => Environment.CurrentManagedThreadId,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        await queue.Enqueue(dispatcher.Dispatch, () => Task.FromResult(1), result).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(dispatcher.ThreadId, await continuation.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task DispatchAsync_AfterBackgroundCompletion_RunsNativeAccessOnDispatcher()
    {
        using var dispatcher = new TestDispatcher();
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = Task.Run(async () =>
        {
            await completed.Task;
            return await DialogQueue.DispatchAsync(dispatcher.Dispatch, () => Environment.CurrentManagedThreadId);
        });
        completed.SetResult();
        Assert.Equal(dispatcher.ThreadId, await operation.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    static TaskCompletionSource<int> NewResult() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    sealed class TestDispatcher : IDisposable
    {
        readonly BlockingCollection<Action> _actions = new();
        readonly Thread _thread;

        public TestDispatcher()
        {
            _thread = new Thread(() =>
            {
                foreach (var action in _actions.GetConsumingEnumerable())
                    action();
            });
            _thread.Start();
        }

        public int ThreadId => _thread.ManagedThreadId;
        public bool IsDispatcherThread => Environment.CurrentManagedThreadId == ThreadId;
        public bool Dispatch(Action action) => _actions.TryAdd(action);

        public void Dispose()
        {
            _actions.CompleteAdding();
            _thread.Join();
            _actions.Dispose();
        }
    }
}
