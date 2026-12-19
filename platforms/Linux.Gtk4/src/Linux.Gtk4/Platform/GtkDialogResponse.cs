namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

internal static class GtkDialogResponse
{
	internal static Action<T> CompleteOnClose<T>(Gtk.Window dialog, T cancel, Action<T> setResult)
	{
		var result = cancel;
		var closing = false;

		dialog.OnCloseRequest += (_, _) =>
		{
			if (!closing)
			{
				closing = true;
				// Let GTK destroy the window and update the active window before resuming the caller.
				GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT_IDLE, () =>
				{
					setResult(result);
					return false;
				});
			}

			return false;
		};

		return value =>
		{
			if (closing)
				return;

			result = value;
			dialog.Close();
		};
	}
}
