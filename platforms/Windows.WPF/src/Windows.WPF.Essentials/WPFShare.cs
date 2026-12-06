using System.Windows.Interop;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;

namespace Microsoft.Maui.Platforms.Windows.WPF.Essentials
{
	public class WPFShare : IShare
	{
		readonly IWpfShareUI _shareUI;

		public WPFShare()
			: this(new WindowsShareUI())
		{
		}

		internal WPFShare(IWpfShareUI shareUI) =>
			_shareUI = shareUI;

		public Task RequestAsync(ShareTextRequest request)
		{
			if (!string.IsNullOrEmpty(request.Uri))
				System.Windows.Clipboard.SetText(request.Uri);
			else if (!string.IsNullOrEmpty(request.Text))
				System.Windows.Clipboard.SetText(request.Text);
			return Task.CompletedTask;
		}

		public Task RequestAsync(ShareFileRequest request)
		{
			ArgumentNullException.ThrowIfNull(request);
			if (request.File is null)
				throw new ArgumentException("No file was specified to share.", nameof(request));

			return ShareFilesAsync(request.Title, [request.File.FullPath]);
		}

		public Task RequestAsync(ShareMultipleFilesRequest request)
		{
			ArgumentNullException.ThrowIfNull(request);
			if (request.Files is null || request.Files.Count == 0)
				throw new ArgumentException("No files were specified to share.", nameof(request));

			return ShareFilesAsync(request.Title, request.Files.Select(static file => file.FullPath).ToList());
		}

		Task ShareFilesAsync(string? title, IReadOnlyList<string> paths)
		{
			// Match WinUI: an empty title falls back to the (first) file name, because the
			// Windows share sheet requires a non-empty DataPackage title.
			var shareTitle = string.IsNullOrWhiteSpace(title) ? System.IO.Path.GetFileName(paths[0]) : title;
			return _shareUI.ShowAsync(shareTitle, paths);
		}
	}

	internal interface IWpfShareUI
	{
		Task ShowAsync(string title, IReadOnlyList<string> filePaths);
	}

	// Shows the Windows share sheet for the app's active top-level window, the same
	// DataTransferManager UI that WinUI's Share uses, via the desktop interop entry points.
	internal sealed class WindowsShareUI : IWpfShareUI
	{

		public async Task ShowAsync(string title, IReadOnlyList<string> filePaths)
		{
			var dispatcher = System.Windows.Application.Current?.Dispatcher;
			// Resolve the owner before awaiting: the file lookups below can take long enough
			// for another window to become active.
			var owner = dispatcher is null || dispatcher.CheckAccess()
				? GetOwner()
				: await dispatcher.InvokeAsync(GetOwner);
			if (owner is null)
				throw new InvalidOperationException("Sharing requires an open application window.");

			var items = new List<IStorageItem>(filePaths.Count);
			foreach (var path in filePaths)
				items.Add(await StorageFile.GetFileFromPathAsync(System.IO.Path.GetFullPath(path)));

			if (dispatcher is null || dispatcher.CheckAccess())
				Show(owner, title, items);
			else
				await dispatcher.InvokeAsync(() => Show(owner, title, items));
		}

		internal static void Show(HwndSource owner, string title, IReadOnlyList<IStorageItem> items)
		{
			// The owner may have closed while the files were being resolved; its handle could
			// then be stale or reused, so never pass it to the share interop.
			if (owner.IsDisposed || owner.Handle == IntPtr.Zero)
				throw new InvalidOperationException("The window that requested the share has closed.");

			var hwnd = owner.Handle;
			var manager = DataTransferManagerInterop.GetForWindow(hwnd);
			TypedEventHandler<DataTransferManager, DataRequestedEventArgs>? handler = null;
			Action release = () => manager.DataRequested -= handler;
			handler = (sender, args) =>
			{
				sender.DataRequested -= handler;
				PendingShareRequests.Complete(hwnd, release);
				args.Request.Data.Properties.Title = title;
				args.Request.Data.SetStorageItems(items);
			};

			manager.DataRequested += handler;
			PendingShareRequests.Set(owner, release);
			try
			{
				DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
			}
			catch
			{
				PendingShareRequests.Release(hwnd);
				throw;
			}
		}

		static HwndSource? GetOwner()
		{
			var app = System.Windows.Application.Current;
			if (app is null)
				return null;

			var window = app.Windows.OfType<System.Windows.Window>().FirstOrDefault(static w => w.IsActive)
				?? app.MainWindow;
			return window is null ? null : System.Windows.PresentationSource.FromVisual(window) as HwndSource;
		}
	}

	// One pending request per window: a share UI that never asked for its data must not
	// leave a stale handler that answers the next request with old items, nor keep the
	// files referenced after its window has closed.
	internal static class PendingShareRequests
	{
		static readonly Dictionary<IntPtr, Action> s_pending = new();
		static readonly HashSet<IntPtr> s_tracked = new();

		internal static bool IsPending(IntPtr hwnd) => s_pending.ContainsKey(hwnd);

		internal static void Set(HwndSource source, Action release)
		{
			var hwnd = source.Handle;
			Release(hwnd);
			s_pending[hwnd] = release;
			if (s_tracked.Add(hwnd))
			{
				EventHandler? onDisposed = null;
				onDisposed = (_, _) =>
				{
					source.Disposed -= onDisposed;
					s_tracked.Remove(hwnd);
					try
					{
						Release(hwnd);
					}
					catch (Exception)
					{
						// The share broker may already be gone with the window; nothing to undo.
					}
				};
				source.Disposed += onDisposed;
			}
		}

		// The request was answered; its handler has already unsubscribed itself.
		internal static void Complete(IntPtr hwnd, Action release)
		{
			if (s_pending.TryGetValue(hwnd, out var current) && ReferenceEquals(current, release))
				s_pending.Remove(hwnd);
		}

		internal static void Release(IntPtr hwnd)
		{
			if (s_pending.Remove(hwnd, out var release))
				release();
		}
	}
}