using System.Threading.Channels;
using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using Microsoft.Extensions.AI;

namespace Microsoft.Maui.Essentials.AI;

public sealed partial class GeminiNanoChatClient
{
	private sealed class DownloadCallback(ChannelWriter<GeminiNanoDownloadUpdate> writer, CancellationToken cancellationToken)
		: Java.Lang.Object, AndroidNative.INativeDownloadCallback
	{
		private readonly TaskCompletionSource _terminated =
			new(TaskCreationOptions.RunContinuationsAsynchronously);

		internal Task Terminated => _terminated.Task;

		public void OnStarted(long bytesToDownload) =>
			writer.TryWrite(new(GeminiNanoDownloadState.Started, bytesToDownload));

		public void OnProgress(long bytesDownloaded) =>
			writer.TryWrite(new(GeminiNanoDownloadState.Progress, bytesDownloaded));

		public void OnComplete()
		{
			writer.TryWrite(new(GeminiNanoDownloadState.Completed, 0));
			writer.TryComplete();
			_terminated.TrySetResult();
		}

		public void OnError(AndroidNative.NativeChatError? error)
		{
			writer.TryComplete(CreateNativeException(error, cancellationToken));
			_terminated.TrySetResult();
		}
	}
}
