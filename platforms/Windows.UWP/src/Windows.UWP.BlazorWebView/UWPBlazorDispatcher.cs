using BlazorDispatcher = Microsoft.AspNetCore.Components.Dispatcher;
using Windows.UI.Core;

namespace Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

internal sealed class UWPBlazorDispatcher(CoreDispatcher dispatcher) : BlazorDispatcher
{
    public override bool CheckAccess() => dispatcher.HasThreadAccess;

    public override Task InvokeAsync(Action workItem)
        => InvokeAsync(() =>
        {
            workItem();
            return true;
        });

    public override Task InvokeAsync(Func<Task> workItem)
        => InvokeAsync(async () =>
        {
            await workItem();
            return true;
        });

    public override Task<TResult> InvokeAsync<TResult>(Func<TResult> workItem)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        if (CheckAccess())
            return Task.FromResult(workItem());

        var completion = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatch(async () => completion.TrySetResult(workItem()), completion);
        return completion.Task;
    }

    public override Task<TResult> InvokeAsync<TResult>(Func<Task<TResult>> workItem)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        if (CheckAccess())
            return workItem();

        var completion = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatch(async () => completion.TrySetResult(await workItem()), completion);
        return completion.Task;
    }

    void Dispatch<TResult>(Func<Task> callback, TaskCompletionSource<TResult> completion)
    {
        try
        {
            _ = dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () =>
            {
                try
                {
                    await callback();
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
            });
        }
        catch (Exception exception)
        {
            completion.TrySetException(exception);
        }
    }
}
