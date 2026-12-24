#if NET11_0_OR_GREATER
using Microsoft.Maui.ApplicationModel;

namespace Microsoft.Maui.Platforms.MacOS.Essentials;

internal sealed class PendingLocationAuthorization(
    Func<PermissionStatus> currentStatus,
    Action cleanup,
    TaskCompletionSource<PermissionStatus>? completionSource = null)
{
    readonly TaskCompletionSource<PermissionStatus> completion =
        completionSource ?? new(TaskCreationOptions.RunContinuationsAsynchronously);
    int completed;

    public Task<PermissionStatus> Task => completion.Task;

    public void StatusChanged()
    {
        if (Volatile.Read(ref completed) != 0)
            return;
        var status = currentStatus();
        if (status != PermissionStatus.Unknown)
            Complete(status);
    }

    public void Cancel()
    {
        if (Volatile.Read(ref completed) == 0)
            Complete(currentStatus());
    }

    public void Fail(Exception exception)
    {
        if (Interlocked.Exchange(ref completed, 1) != 0)
            return;
        try
        {
            cleanup();
        }
        finally
        {
            completion.TrySetException(exception);
        }
    }

    void Complete(PermissionStatus status)
    {
        if (Interlocked.Exchange(ref completed, 1) != 0)
            return;
        try
        {
            cleanup();
        }
        finally
        {
            completion.TrySetResult(status);
        }
    }
}
#endif
