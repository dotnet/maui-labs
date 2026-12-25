#if !NET10_0
#nullable enable
using System;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Platform;

namespace Microsoft.Maui.Platforms.Windows.WPF
{
	/// <summary>
	/// Presents MAUI modal pages in the WPF window's modal overlay host.
	/// </summary>
	public sealed class WPFModalNavigationPlatformFactory : IModalNavigationPlatformFactory
	{
		public IModalNavigationPlatform? CreateModalNavigationPlatform(IModalNavigationHost host) =>
			new WPFModalNavigationPlatform(host);
	}

	sealed class WPFModalNavigationPlatform : IModalNavigationPlatform
	{
		readonly IModalNavigationHost _host;
		bool _disposed;
		Page? _pushing;
		TaskCompletionSource? _pushCommitted;
		readonly Dictionary<TaskCompletionSource, (Page Page, Action<bool> Release)> _pendingCommits = new();

		public WPFModalNavigationPlatform(IModalNavigationHost host)
		{
			_host = host;
		}

		public bool IsReady => !_disposed && _host.IsWindowReady && GetPlatformWindow() is not null;

		public Task PushModalAsync(Page modal, bool animated)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			var window = GetRequiredPlatformWindow();
			// A pop still waiting on an earlier push of this page belongs to an attempt that failed after
			// presenting (a throwing NavigatedTo handler). This push's ModalPushed must not complete it, or Controls'
			// pop bookkeeping would remove the page this push presents; cancelling it would instead surface an
			// exception to the app and roll Controls' platform stack back. Leave it pending, detached from this push.
			foreach (var (page, release) in _pendingCommits.Values.ToArray())
			{
				if (page == modal)
					release(false);
			}
			var outer = (_pushing, _pushCommitted);
			_pushing = modal;
			_pushCommitted = null;
			try
			{
				ModalNavigationManager.PushModal(window, modal, _host.MauiContext, animated);
			}
			catch
			{
				// Controls treats a push that throws here as never presented (it drops the page from its platform
				// stack), so take the overlay back down if an app callback the push raised (such as a covered view's
				// Unfocused) threw after it was added. The push's own exception is the one the app sees.
				try
				{
					ModalNavigationManager.DiscardFailedPush(window, modal);
				}
				catch
				{
				}
				// Controls won't commit a push that failed here; don't hold back a pop waiting on it.
				if (_pushCommitted is not null && _pendingCommits.TryGetValue(_pushCommitted, out var gate))
					gate.Release(true);
				throw;
			}
			finally
			{
				// A push of this same page from inside the outer push may have detached the outer gate.
				if (outer._pushCommitted is { } outerGate && !_pendingCommits.ContainsKey(outerGate))
					outer._pushCommitted = null;
				(_pushing, _pushCommitted) = outer;
			}
			return Task.CompletedTask;
		}

		public Task PopModalAsync(Page modal, bool animated)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			var pop = ModalNavigationManager.PopModalAsync(GetRequiredPlatformWindow(), modal, animated);
			// Only the page whose push is still running is uncommitted; a page above it was pushed by a nested
			// frame that Controls already committed, so its pop needs no wait.
			if (_pushing is not { } pushing || modal != pushing)
				return pop;

			// A pop requested from a callback the push raised (such as a covered view's Unfocused) runs
			// before Controls finishes that push. Controls must not complete the pop until it has raised
			// ModalPushed, or it raises ModalPopped first and leaves the popped page among the window's
			// children. A dispatcher turn is not enough: a nested message loop could run it mid-push.
			_pushCommitted ??= WhenPushed(pushing);
			return AfterAsync(_pushCommitted.Task, pop);
		}

		TaskCompletionSource WhenPushed(Page pushing)
		{
			var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var window = _host.Window;
			void Release(bool complete)
			{
				window.ModalPushed -= OnPushed;
				// A ModalPushed invocation already in flight can still call a detached gate's handler.
				if (!_pendingCommits.Remove(committed))
					return;
				if (complete)
					committed.TrySetResult();
			}
			void OnPushed(object? sender, ModalPushedEventArgs e)
			{
				if (e.Modal != pushing)
					return;
				// Controls takes a page off the requested stack when its pop is requested, so the push this pop
				// waits on publishes a page that is no longer requested. If it is requested again, this publishes a
				// later presentation of it (the waited push failed, or this platform was replaced): completing the
				// pop would make Controls dismiss that presentation's bookkeeping, so detach instead.
				Release(!window.Navigation.ModalStack.Contains(pushing));
			}
			window.ModalPushed += OnPushed;
			_pendingCommits.Add(committed, (pushing, Release));
			return committed;
		}

		static async Task AfterAsync(Task pushCommitted, Task pop)
		{
			await pushCommitted;
			await pop;
		}

		public void PageAttached()
		{
		}

		public void Dispose()
		{
			if (_disposed)
				return;

			_disposed = true;
			// Pops still waiting on their push stay subscribed. Controls disposes the platform both when the window
			// closes and when its handler is replaced, possibly before it publishes the push the pop waits on (from
			// NavigatedFrom), and that ModalPushed must still release the pop so the page leaves the visual children.
			// Settling them here would run Controls' pop bookkeeping too early, or, if cancelled, roll its stack back.
			if (GetPlatformWindow() is { } window)
				ModalNavigationManager.ClearModals(window);
		}

		System.Windows.Window GetRequiredPlatformWindow() =>
			GetPlatformWindow() ?? throw new InvalidOperationException("The WPF window handler has not been created.");

		System.Windows.Window? GetPlatformWindow() =>
			(_host.Window.Handler as IElementHandler)?.PlatformView as System.Windows.Window;
	}
}
#endif
