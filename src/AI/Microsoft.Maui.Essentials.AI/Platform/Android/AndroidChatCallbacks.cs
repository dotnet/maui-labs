using System.Threading.Channels;
using AndroidNative = Com.Microsoft.Maui.Essentials.AI;
using Microsoft.Extensions.AI;

namespace Microsoft.Maui.Essentials.AI;

/// <summary>Completes with the native model status, or the provider's managed exception.</summary>
internal sealed class AndroidCheckStatusCallback(
	Func<AndroidNative.NativeChatError?, CancellationToken, Exception> createException,
	CancellationToken cancellationToken)
	: Java.Lang.Object, AndroidNative.INativeCheckStatusCallback
{
	private readonly TaskCompletionSource<AndroidNative.NativeModelStatus> _response =
		new(TaskCreationOptions.RunContinuationsAsynchronously);

	internal Task<AndroidNative.NativeModelStatus> Response => _response.Task;

	public void OnComplete(AndroidNative.NativeModelStatus status) =>
		_response.TrySetResult(status);

	public void OnError(AndroidNative.NativeChatError? error) =>
		_response.TrySetException(createException(error, cancellationToken));
}

/// <summary>Completes with the terminal native response of a non-streaming request.</summary>
internal sealed class AndroidChatResponseCallback(AndroidChatClient client, CancellationToken cancellationToken) :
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
			OnError(new AndroidNative.NativeChatError($"{client.DisplayName} returned no response.", 0, null));
			return;
		}

		_response.TrySetResult(response);
	}

	public void OnError(AndroidNative.NativeChatError? error) =>
		_response.TrySetException(client.CreateNativeException(error, cancellationToken));
}

/// <summary>Writes streamed text, optional thoughts, and the final update to a channel.</summary>
internal sealed class AndroidStreamingChatCallback(
	AndroidChatClient client,
	ChannelWriter<ChatResponseUpdate> writer,
	ChatOptions? options,
	CancellationToken cancellationToken) :
	Java.Lang.Object,
	AndroidNative.INativeChatCallback
{
	private readonly bool _includeThoughts = options?.Reasoning?.Output == ReasoningOutput.Full;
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
		if (!_includeThoughts || string.IsNullOrEmpty(thought))
			return;

		writer.TryWrite(new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent(thought)])
		{
			ModelId = modelName,
		});
	}

	public void OnComplete(AndroidNative.NativeChatResponse? response)
	{
		if (response is null)
		{
			OnError(new AndroidNative.NativeChatError($"{client.DisplayName} returned no response.", 0, null));
			return;
		}

		try
		{
			writer.TryWrite(client.CreateFinalUpdate(response, options));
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
			writer.TryComplete(client.CreateNativeException(error, cancellationToken));
		}
		finally
		{
			_terminated.TrySetResult();
		}
	}
}
