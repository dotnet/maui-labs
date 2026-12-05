using System.Collections.Concurrent;
using Microsoft.Extensions.AI;
using Xunit;

namespace Microsoft.Maui.Essentials.AI.DeviceTests;

/// <summary>
/// Callers resume on their own SynchronizationContext (a UI thread, for example) without the client marshalling:
/// native chunks arrive on library threads, but the caller's awaits capture and restore its context.
/// </summary>
[Collection(nameof(LiteRtLmCollection))]
public class CApiThreadingTests
{
	[Fact]
	public Task StreamingAndResponses_ResumeOnCallersContext() => SingleThreadContext.RunAsync(async () =>
	{
		var uiThread = Environment.CurrentManagedThreadId;
		using var client = new LiteRtLmTestChatClient();
		var options = new ChatOptions { Temperature = 0, MaxOutputTokens = 16 };

		var response = await client.GetResponseAsync("Say hello.", options);
		Assert.Equal(uiThread, Environment.CurrentManagedThreadId);
		Assert.NotEmpty(response.Text);

		var updates = 0;
		await foreach (var update in client.GetStreamingResponseAsync("Count to five.", options))
		{
			Assert.Equal(uiThread, Environment.CurrentManagedThreadId);
			updates++;
		}
		Assert.Equal(uiThread, Environment.CurrentManagedThreadId);
		Assert.True(updates > 1);
	});

	/// <summary>A one-thread context like a UI dispatcher.</summary>
	private sealed class SingleThreadContext : SynchronizationContext
	{
		private readonly BlockingCollection<(SendOrPostCallback, object?)> _queue = new();

		public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

		public static Task RunAsync(Func<Task> body)
		{
			var done = new TaskCompletionSource();
			var thread = new Thread(() =>
			{
				var context = new SingleThreadContext();
				SetSynchronizationContext(context);
				var task = body();
				task.ContinueWith(_ => context._queue.CompleteAdding(), TaskScheduler.Default);
				foreach (var (callback, state) in context._queue.GetConsumingEnumerable())
					callback(state);
				if (task.Exception is { } error) done.SetException(error.InnerExceptions); else done.SetResult();
			});
			thread.Start();
			return done.Task;
		}
	}
}
