namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>
/// Shows dialogs one at a time, because UWP throws if a second ContentDialog is opened.
/// Has no native dependencies, so it is unit tested.
/// </summary>
internal sealed class DialogQueue
{
    Task _tail = Task.CompletedTask;
    readonly object _gate = new();

    /// <summary>Completes <paramref name="result"/> once the dialog has been shown and closed.</summary>
    public Task Enqueue<T>(Func<Action, bool> dispatch, Func<Task<T>> show, TaskCompletionSource<T> result)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task previous;
        lock (_gate)
        {
            previous = _tail;
            _tail = finished.Task;
        }
        _ = Run(previous, dispatch, show, result, finished);
        return finished.Task;
    }

    // Never faults, so one failed dialog doesn't block the ones behind it.
    static async Task Run<T>(Task previous, Func<Action, bool> dispatch, Func<Task<T>> show,
        TaskCompletionSource<T> result, TaskCompletionSource finished)
    {
        try
        {
            await previous.ConfigureAwait(false);
            var operation = await DispatchAsync(dispatch, show).ConfigureAwait(false);
            var value = await operation.ConfigureAwait(false);
            await DispatchAsync(dispatch, () => result.TrySetResult(value)).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            result.TrySetException(exception);
        }
        finally
        {
            finished.TrySetResult();
        }
    }

    internal static Task<T> DispatchAsync<T>(Func<Action, bool> dispatch, Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            if (!dispatch(() =>
            {
                try
                {
                    completion.TrySetResult(action());
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
            }))
                completion.TrySetException(new InvalidOperationException("The dialog could not be dispatched to the UI thread."));
        }
        catch (Exception exception)
        {
            completion.TrySetException(exception);
        }
        return completion.Task;
    }
}
