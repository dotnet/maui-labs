using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using LiteRtLmNative = Com.Microsoft.Maui.Essentials.AI.Litertlm;

namespace Microsoft.Maui.Essentials.AI;

public sealed partial class LiteRtLmChatClient
{
	private sealed class LoadCallback(CancellationToken cancellationToken)
		: Java.Lang.Object, LiteRtLmNative.INativeLoadCallback
	{
		private readonly TaskCompletionSource _completed =
			new(TaskCreationOptions.RunContinuationsAsynchronously);

		internal Task Completed => _completed.Task;

		public void OnComplete(int backend) => _completed.TrySetResult();

		public void OnError(AndroidNative.NativeChatError? error) =>
			_completed.TrySetException(CreateNativeException(error, cancellationToken));
	}
}
