namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

/// <summary>
/// Remembers the thread a handler was created on (the GTK thread) so work that arrives from another
/// thread, such as a collection change, can be posted back to it.
/// </summary>
internal sealed class GtkUiThread
{
	readonly int _threadId = Environment.CurrentManagedThreadId;

	public bool IsCurrent => Environment.CurrentManagedThreadId == _threadId;

	public void Post(Action action)
	{
		GLib.Functions.IdleAdd(0, () =>
		{
			try
			{
				action();
			}
			catch (Exception ex)
			{
				Console.WriteLine($"[GtkUiThread] Posted action failed: {ex}");
			}
			return false;
		});
	}
}
