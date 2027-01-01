namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>
/// Shows dialogs one at a time, because UWP throws if a second ContentDialog is opened.
/// Has no native dependencies, so it is unit tested.
/// </summary>
internal sealed class DialogQueue
{
    Task _tail = Task.CompletedTask;

    /// <summary>Completes <paramref name="result"/> once the dialog has been shown and closed.</summary>
    public Task Enqueue<T>(Func<Task<T>> show, TaskCompletionSource<T> result) =>
        _tail = Run(_tail, show, result);

    // Never faults, so one failed dialog doesn't block the ones behind it.
    static async Task Run<T>(Task previous, Func<Task<T>> show, TaskCompletionSource<T> result)
    {
        await previous;
        // Lets _tail be assigned before show() can request another dialog.
        await Task.Yield();
        try
        {
            result.TrySetResult(await show());
        }
        catch (Exception exception)
        {
            result.TrySetException(exception);
        }
    }
}
