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
	/// <remarks>
	/// Native loading can't be interrupted, so cancellation only stops waiting: the load completes and later
	/// requests use it. The callback and cancellation handle stay alive until the native side reports.
	/// </remarks>
	internal static async Task LoadAsync(
		Func<LiteRtLmNative.INativeLoadCallback, AndroidNative.NativeCancellation> load,
		CancellationToken cancellationToken)
	{
		var callback = new LiteRtLmLoadCallback(CancellationToken.None);
		var cancellation = load(callback);
		_ = callback.Completed.ContinueWith(completed =>
		{
			_ = completed.Exception;
			cancellation.Dispose();
			callback.Dispose();
		}, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
		await callback.Completed.WaitAsync(cancellationToken).ConfigureAwait(false);
	}
}
