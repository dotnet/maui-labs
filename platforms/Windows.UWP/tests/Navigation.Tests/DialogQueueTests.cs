namespace Microsoft.Maui.Platforms.Windows.UWP.Navigation.Tests;

public class DialogQueueTests
{
    [Fact]
    public async Task Enqueue_WhileADialogIsOpen_WaitsForItToClose()
    {
        var queue = new DialogQueue();
        var close = new TaskCompletionSource<int>();
        var opened = new List<int>();
        var first = new TaskCompletionSource<int>();
        var second = new TaskCompletionSource<int>();

        _ = queue.Enqueue(() => { opened.Add(1); return close.Task; }, first);
        var last = queue.Enqueue(() => { opened.Add(2); return Task.FromResult(2); }, second);
        await Task.Delay(50);
        Assert.Equal(new[] { 1 }, opened);

        close.SetResult(1);
        await last;

        Assert.Equal(new[] { 1, 2 }, opened);
        Assert.Equal(1, await first.Task);
        Assert.Equal(2, await second.Task);
    }

    [Fact]
    public async Task Enqueue_WhenADialogFails_FaultsItAndShowsTheNext()
    {
        var queue = new DialogQueue();
        var failed = new TaskCompletionSource<int>();
        var next = new TaskCompletionSource<int>();

        _ = queue.Enqueue<int>(() => throw new InvalidOperationException("no window"), failed);
        await queue.Enqueue(() => Task.FromResult(1), next);

        await Assert.ThrowsAsync<InvalidOperationException>(() => failed.Task);
        Assert.Equal(1, await next.Task);
    }
}
