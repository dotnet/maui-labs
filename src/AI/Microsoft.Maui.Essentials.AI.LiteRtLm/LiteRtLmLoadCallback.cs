using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using LiteRtLmNative = Com.Microsoft.Maui.Essentials.AI.Litertlm;

namespace Microsoft.Maui.Essentials.AI;

internal sealed class LiteRtLmLoadCallback(CancellationToken cancellationToken)
	: Java.Lang.Object, LiteRtLmNative.INativeLoadCallback
{
	private readonly TaskCompletionSource _completed =
		new(TaskCreationOptions.RunContinuationsAsynchronously);

	internal Task Completed => _completed.Task;

	public void OnComplete(int backend) => _completed.TrySetResult();

	public void OnError(AndroidNative.NativeChatError? error) =>
		_completed.TrySetException(LiteRtLmChatClient.CreateNativeException(error, cancellationToken));

	/// <summary>Starts a native model load and waits for it, or until <paramref name="cancellationToken"/> is cancelled.</summary>
	internal static async Task LoadAsync(
		Func<LiteRtLmNative.INativeLoadCallback, AndroidNative.NativeCancellation> load,
		CancellationToken cancellationToken)
	{
		var callback = new LiteRtLmLoadCallback(cancellationToken);
		var cancellation = load(callback);
		// Native loading can't be interrupted; keep the callback alive until it reports, but stop waiting on cancellation.
		_ = callback.Completed.ContinueWith(completed =>
		{
			_ = completed.Exception;
			cancellation.Dispose();
			callback.Dispose();
		}, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
		using var registration = cancellationToken.Register(() =>
		{
			if (!callback.Completed.IsCompleted)
				cancellation.Cancel();
		});
		await callback.Completed.WaitAsync(cancellationToken).ConfigureAwait(false);
	}
}
