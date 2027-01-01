namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

/// <summary>
/// Runs layout work in the update phase of a frame, like a GTK tick callback, without keeping the
/// frame clock running. A tick callback that stays installed makes GTK produce every frame, also in
/// an idle or hidden window. This one is installed only while there is work: after each frame GTK
/// produced for its own reasons, which is the only time an allocation can have changed, it asks
/// whether the work is needed and runs it in the next frame.
/// </summary>
internal sealed class GtkOnDemandTick : IDisposable
{
	readonly Gtk.Widget _widget;
	readonly Func<bool> _isNeeded;
	readonly Func<bool> _run;
	Gdk.FrameClock? _clock;
	uint _tickId;
	bool _running;
	bool _disposed;

	/// <param name="widget">The widget whose frame clock is used.</param>
	/// <param name="isNeeded">Whether there is work. Called after every frame, so it must be cheap.</param>
	/// <param name="run">Does the work. Returns false to stop until <see cref="Start"/> is called again.</param>
	public GtkOnDemandTick(Gtk.Widget widget, Func<bool> isNeeded, Func<bool> run)
	{
		_widget = widget;
		_isNeeded = isNeeded;
		_run = run;
		widget.OnRealize += OnRealize;
		widget.OnUnrealize += OnUnrealize;
	}

	/// <summary>Whether it watches the frames: started, and not stopped by its own work since.</summary>
	public bool IsStarted { get; private set; }

	/// <summary>Watches the frames from now on, and runs once in the next one.</summary>
	public void Start()
	{
		if (_disposed)
			return;
		IsStarted = true;
		if (_widget.GetRealized())
			WatchClock();
		Request();
	}

	/// <summary>Runs once in the next frame, for a change that is not an allocation.</summary>
	public void Request()
	{
		// Work that comes up during a run is found when that frame ends.
		if (!IsStarted || _running || _tickId != 0)
			return;
		_tickId = _widget.AddTickCallback((_, _) => Tick());
	}

	bool Tick()
	{
		_tickId = 0;
		if (!IsStarted)
			return false;
		_running = true;
		try
		{
			if (!_run())
				Stop();
		}
		finally
		{
			_running = false;
		}
		return false;
	}

	void OnRealize(Gtk.Widget sender, EventArgs args)
	{
		if (IsStarted)
			WatchClock();
	}

	// A widget gets another clock when it is realized in another window.
	void OnUnrealize(Gtk.Widget sender, EventArgs args) => UnwatchClock();

	void WatchClock()
	{
		if (_clock != null)
			return;
		_clock = _widget.GetFrameClock();
		if (_clock != null)
			_clock.OnAfterPaint += OnAfterPaint;
	}

	void UnwatchClock()
	{
		if (_clock != null)
			_clock.OnAfterPaint -= OnAfterPaint;
		_clock = null;
	}

	void OnAfterPaint(Gdk.FrameClock sender, EventArgs args)
	{
		if (IsStarted && _isNeeded())
			Request();
	}

	void Stop()
	{
		IsStarted = false;
		UnwatchClock();
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		Stop();
		_widget.OnRealize -= OnRealize;
		_widget.OnUnrealize -= OnUnrealize;
		if (_tickId != 0)
			_widget.RemoveTickCallback(_tickId);
		_tickId = 0;
	}
}
