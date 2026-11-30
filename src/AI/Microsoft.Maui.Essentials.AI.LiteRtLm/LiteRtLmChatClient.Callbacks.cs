using System.Threading.Channels;
using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using LiteRtLmNative = Com.Microsoft.Maui.Essentials.AI.Litertlm;
using Microsoft.Extensions.AI;

namespace Microsoft.Maui.Essentials.AI;

public sealed partial class LiteRtLmChatClient
{
	private sealed class CheckStatusCallback(CancellationToken cancellationToken)
		: Java.Lang.Object, AndroidNative.INativeCheckStatusCallback
	{
		private readonly TaskCompletionSource<AndroidNative.NativeModelStatus> _response =
			new(TaskCreationOptions.RunContinuationsAsynchronously);

		internal Task<AndroidNative.NativeModelStatus> Response => _response.Task;

		public void OnComplete(AndroidNative.NativeModelStatus status) =>
			_response.TrySetResult(status);

		public void OnError(AndroidNative.NativeChatError? error) =>
			_response.TrySetException(CreateNativeException(error, cancellationToken));
	}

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

	private sealed class ResponseCallback(CancellationToken cancellationToken) :
		Java.Lang.Object,
		AndroidNative.INativeChatCallback
	{
		private readonly TaskCompletionSource<AndroidNative.NativeChatResponse> _response =
			new(TaskCreationOptions.RunContinuationsAsynchronously);

		internal Task<AndroidNative.NativeChatResponse> Response => _response.Task;

		// Non-streaming requests use only the terminal response callback.
		public void OnText(string? text, string modelName)
		{
		}

		public void OnThought(string? thought, string modelName)
		{
		}

		public void OnComplete(AndroidNative.NativeChatResponse? response)
		{
			if (response is null)
			{
				OnError(new AndroidNative.NativeChatError(
					"LiteRT-LM returned no response.",
					0,
					null));
				return;
			}

			_response.TrySetResult(response);
		}

		public void OnError(AndroidNative.NativeChatError? error) =>
			_response.TrySetException(CreateNativeException(error, cancellationToken));
	}

	private sealed class StreamingResponseCallback(
		ChannelWriter<ChatResponseUpdate> writer,
		bool includeThoughts,
		ChatOptions? options,
		CancellationToken cancellationToken) :
		Java.Lang.Object,
		AndroidNative.INativeChatCallback
	{
		private readonly TaskCompletionSource _terminated =
			new(TaskCreationOptions.RunContinuationsAsynchronously);

		internal Task Terminated => _terminated.Task;

		public void OnText(string? text, string modelName)
		{
			if (string.IsNullOrEmpty(text))
				return;

			writer.TryWrite(new ChatResponseUpdate(ChatRole.Assistant, text)
			{
				ModelId = modelName,
			});
		}

		public void OnThought(string? thought, string modelName)
		{
			if (!includeThoughts || string.IsNullOrEmpty(thought))
				return;

			writer.TryWrite(new ChatResponseUpdate(
				ChatRole.Assistant,
				[new TextReasoningContent(thought)])
			{
				ModelId = modelName,
			});
		}

		public void OnComplete(AndroidNative.NativeChatResponse? response)
		{
			if (response is null)
			{
				OnError(new AndroidNative.NativeChatError(
					"LiteRT-LM returned no response.",
					0,
					null));
				return;
			}

			try
			{
				writer.TryWrite(CreateFinalUpdate(response, options));
				writer.TryComplete();
			}
			catch (Exception exception)
			{
				writer.TryComplete(exception);
			}
			finally
			{
				_terminated.TrySetResult();
			}
		}

		public void OnError(AndroidNative.NativeChatError? error)
		{
			try
			{
				writer.TryComplete(CreateNativeException(error, cancellationToken));
			}
			finally
			{
				_terminated.TrySetResult();
			}
		}
	}
}
