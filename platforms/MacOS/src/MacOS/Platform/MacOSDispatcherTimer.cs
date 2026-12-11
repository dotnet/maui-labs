using Foundation;
using Microsoft.Maui.Dispatching;

using Microsoft.Maui.Platforms.MacOS.Handlers;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

public class MacOSDispatcherTimer : IDispatcherTimer
{
    NSTimer? _timer;
    TimeSpan _interval = TimeSpan.FromMilliseconds(16);

    public TimeSpan Interval
    {
        get => _interval;
        set => _interval = value;
    }

    public bool IsRepeating { get; set; } = true;

    public bool IsRunning { get; private set; }

    public event EventHandler? Tick;

    public void Start()
    {
        if (IsRunning)
            return;

        IsRunning = true;
        _timer = NSTimer.CreateRepeatingScheduledTimer(
            _interval,
            t =>
            {
                // A timer that doesn't repeat is finished before its Tick runs, not after: a handler that
                // starts it again (or stops and starts it) would otherwise be undone as soon as it returned.
                if (!IsRepeating)
                    Stop();
                Tick?.Invoke(this, EventArgs.Empty);
            });
    }

    public void Stop()
    {
        if (!IsRunning)
            return;

        IsRunning = false;
        _timer?.Invalidate();
        _timer = null;
    }
}
