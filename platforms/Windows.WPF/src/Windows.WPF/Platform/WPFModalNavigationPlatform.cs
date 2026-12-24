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

		public WPFModalNavigationPlatform(IModalNavigationHost host)
		{
			_host = host;
		}

		public bool IsReady => !_disposed && _host.IsWindowReady && GetPlatformWindow() is not null;

		public Task PushModalAsync(Page modal, bool animated)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			ModalNavigationManager.PushModal(GetRequiredPlatformWindow(), modal, _host.MauiContext, animated);
			return Task.CompletedTask;
		}

		public Task PopModalAsync(Page modal, bool animated)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			return ModalNavigationManager.PopModalAsync(GetRequiredPlatformWindow(), modal, animated);
		}

		public void PageAttached()
		{
		}

		public void Dispose()
		{
			if (_disposed)
				return;

			_disposed = true;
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
