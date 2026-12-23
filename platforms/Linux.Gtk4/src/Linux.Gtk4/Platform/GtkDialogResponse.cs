namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

internal static class GtkDialogResponse
{
	internal static Action<T> CompleteOnClose<T>(Gtk.Window dialog, T cancel, Action<T> setResult)
	{
		var result = cancel;
		var responded = false;
		var completed = false;

		// `unmap` fires for every way the window goes away: Close() and a window-manager close, but also
		// Destroy() during teardown, which skips `close-request`.
		dialog.OnUnmap += (_, _) =>
		{
			// A window that unmaps but is still visible (e.g. hidden with its parent) has not been dismissed.
			if (completed || dialog.GetVisible())
				return;

			completed = true;
			// Let GTK finish destroying the window and update the active window before resuming the caller.
			GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
			{
				setResult(result);
				return false;
			});
		};

		return value =>
		{
			if (responded || completed)
				return;

			responded = true;
			result = value;
			dialog.Close();
		};
	}
}
