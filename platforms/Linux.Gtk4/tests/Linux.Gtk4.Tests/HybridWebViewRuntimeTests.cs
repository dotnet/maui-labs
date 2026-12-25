using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Xunit.Abstractions;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public sealed class HybridWebViewRuntimeTests(ITestOutputHelper output)
{
	[GtkRuntimeFact]
	public void PackagedPage_UsesOriginCheckedBridge_AndDisconnectCancelsPendingCalls()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		// GirCore 0.8.1 removes a finalized wrapper's toggle ref through g_main_context_invoke. While
		// no thread owns the default context, that runs on the .NET finalizer thread and disposes
		// WebKit objects there, which can abort the process. Owning the context defers it to an idle
		// on this thread. Acquire, drain and release here: xUnit may dispose the class elsewhere.
		var context = GLib.MainContext.Default();
		var acquiring = Stopwatch.StartNew();
		while (!context.Acquire())
		{
			Assert.True(acquiring.Elapsed < TimeSpan.FromSeconds(10), "Could not own the default GLib main context.");
			Thread.Sleep(1);
		}
		try
		{
			VerifyPackagedPage();
		}
		finally
		{
			try
			{
				// Finalize what the test left behind while this thread still owns the context, then
				// run the removals GirCore queued, so WebKit teardown happens here and not at exit.
				for (var pass = 0; pass < 3; pass++)
				{
					GC.Collect();
					GC.WaitForPendingFinalizers();
					for (var i = 0; i < 1000 && context.Pending(); i++)
						context.Iteration(false);
				}
			}
			finally
			{
				context.Release();
			}
		}
	}

	// Not inlined, so the test's wrappers are unreachable when the caller forces finalization.
	[MethodImpl(MethodImplOptions.NoInlining)]
	void VerifyPackagedPage()
	{
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var context = new GtkMauiContext(app.Services);

		// Plain WebView already uses maui-app on the default WebKit context.
		var plain = new WebView { Source = "web/index.html" };
		using var plainNative = Assert.IsType<WebKit.WebView>(plain.ToPlatform(context));
		var view = new HybridWebView { HybridRoot = "hybrid-test", DefaultFile = "start.html" };
		var target = new BridgeTarget();
#if NET11_0_OR_GREATER
		view.SetInvokeJavaScriptTarget(target, HybridTestJson.Default);
#else
		view.SetInvokeJavaScriptTarget(target);
#endif
		var messages = new List<string?>();
		view.RawMessageReceived += (_, args) => messages.Add(args.Message);
		using var native = Assert.IsType<WebKit.WebView>(view.ToPlatform(context));
		output.WriteLine($"WebKitGTK {WebKit.Functions.GetMajorVersion()}.{WebKit.Functions.GetMinorVersion()}.{WebKit.Functions.GetMicroVersion()}");
		using var window = Gtk.Window.New();
		window.SetDefaultSize(480, 360);
		window.SetChild(native);
		window.Present();
		try
		{
			WaitUntil(() => messages.Count > 0, "the MAUI script sending the ready message");
			Assert.Equal("ready:rgb(24, 55, 96)", messages[0]);
			Assert.Equal("app://0.0.0.1/", native.GetUri());
			Assert.Equal("200|404|404|404|200", Result(Invoke(view, "probeAssets", "ignored")));
			Assert.Equal("GTK hybrid fixture", Result(view.EvaluateJavaScriptAsync("document.title")));
			Assert.Equal("true", Result(view.EvaluateJavaScriptAsync(
				"typeof window.webkit?.messageHandlers?.webwindowinterop === 'undefined'")));

			const string raw = "pipes | newline\n literal %20 ✨";
			view.SendRawMessage(raw);
			WaitUntil(() => messages.Count >= 2, "the raw message echo");
			Assert.Equal($"reply:{raw}", messages[1]);
			Assert.Equal("js:sample", Result(Invoke(view, "echoAsync", "sample")));
			Assert.Equal("const:sample", Result(Invoke(view, "lexicalEcho", "sample")));
			Assert.Equal("✨ sample é", Result(Invoke(view, "unicodeEcho", "sample")));
			Assert.Null(Result(Invoke(view, "returnNull", "ignored")));
			var failure = Assert.ThrowsAny<Exception>(() => Result(Invoke(view, "throwError", "ignored")));
			Assert.Contains("js failure ✨", failure.Message);
			Assert.Equal("TypeError", failure.InnerException?.Data["JavaScriptErrorName"]);
			Assert.Throws<ArgumentException>(() => Result(Invoke(view, "echoAsync('x');window.injected=1;echoAsync", "x")));
			Assert.Equal("false", Result(view.EvaluateJavaScriptAsync("'injected' in window")));
			Assert.Equal("dotnet:sample", Result(Invoke(view, "callDotNet", "sample")));
			Assert.Equal("dotnet:✨", Result(Invoke(view, "callDotNet", "✨")));

			// Interleave .NET->JS calls that each call back into .NET with ones answered by JS alone.
			var values = Enumerable.Range(0, 8).Select(i => $"item-{i}").ToArray();
			Assert.Equal(values.Select(value => $"dotnet:{value}"),
				Result(Task.WhenAll(values.Select(value => Invoke(view, "callDotNet", value)))));
			var mixed = values.Select((value, i) => Invoke(view, i % 2 == 0 ? "callDotNet" : "lexicalEcho", value));
			Assert.Equal(values.Select((value, i) => i % 2 == 0 ? $"dotnet:{value}" : $"const:{value}"),
				Result(Task.WhenAll(mixed)));
			Assert.Equal("405|403", Result(Invoke(view, "probeInvokeRoute", "ignored")));
			Assert.Equal("blocked", Result(Invoke(view, "probeForeignFrame", "ignored")));
			Assert.Equal(0, target.ForeignCalls);
			Assert.DoesNotContain("foreign", messages);
			Assert.DoesNotContain("reply:blocked", messages);

			var pending = Invoke(view, "waitForever", "ignored");
			WaitUntil(() => Result(view.EvaluateJavaScriptAsync("String(!!window.waitStarted)")) == "true",
				"the pending invocation starting in JavaScript");
			Result(view.EvaluateJavaScriptAsync("localStorage.setItem('persisted', 'kept')"));
			window.SetChild(null);
			view.Handler!.DisconnectHandler();
			Assert.ThrowsAny<OperationCanceledException>(() => Result(pending));

			using var replacement = Assert.IsType<WebKit.WebView>(view.ToPlatform(context));
			window.SetChild(replacement);
			WaitUntil(() => messages.Count >= 3, "the remounted view's ready message");
			Assert.Equal("ready:rgb(24, 55, 96)", messages[2]);
			Assert.Equal("app://0.0.0.1", Result(view.EvaluateJavaScriptAsync("location.origin")));
			Assert.Equal("kept", Result(view.EvaluateJavaScriptAsync("localStorage.getItem('persisted')")));
			Assert.Equal("dotnet:remount", Result(Invoke(view, "callDotNet", "remount")));
			window.SetChild(null);
			view.Handler?.DisconnectHandler();
		}
		finally
		{
			window.SetChild(null);
			view.Handler?.DisconnectHandler();
			plain.Handler?.DisconnectHandler();
			window.Destroy();
		}
	}

	static Task<string?> Invoke(HybridWebView view, string method, string value) =>
		view.InvokeJavaScriptAsync(method, HybridTestJson.Default.String, [value], [HybridTestJson.Default.String]);

	static T Result<T>(Task<T> task)
	{
		WaitUntil(() => task.IsCompleted, "the managed task completing");
		return task.GetAwaiter().GetResult();
	}

	static void WaitUntil(Func<bool> done, string operation)
	{
		var context = GLib.MainContext.Default();
		var elapsed = Stopwatch.StartNew();
		while (!done())
		{
			Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(15), $"Timed out waiting for {operation}.");
			context.Iteration(false);
			Thread.Sleep(5);
		}
	}

	public sealed class BridgeTarget
	{
		public int ForeignCalls { get; private set; }

		public async Task<string> Echo(string value)
		{
			if (value == "foreign")
				ForeignCalls++;
			await Task.Delay(value[^1] % 5 * 10);
			return $"dotnet:{value}";
		}
	}
}

[JsonSerializable(typeof(string))]
partial class HybridTestJson : JsonSerializerContext;
