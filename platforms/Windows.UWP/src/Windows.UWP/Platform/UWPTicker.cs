using Microsoft.Maui.Animations;
using Windows.System;
using Windows.UI.ViewManagement;

namespace Microsoft.Maui.Platforms.Windows.UWP;

internal sealed class UWPTicker : Ticker
{
    readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread()
        ?? throw new InvalidOperationException("The UWP animation ticker must be created on the UI thread.");
    readonly UISettings _settings = new();
    readonly int _threadId = Environment.CurrentManagedThreadId;
    DispatcherQueueTimer? _timer;
    int _requested;

    public UWPTicker() => base.SystemEnabled = _settings.AnimationsEnabled;

    public override bool IsRunning => Volatile.Read(ref _timer) is not null;

    public override bool SystemEnabled
    {
        get
        {
            if (Environment.CurrentManagedThreadId == _threadId)
                base.SystemEnabled = _settings.AnimationsEnabled;
            return base.SystemEnabled;
        }
        protected set => base.SystemEnabled = value;
    }

    public override void Start()
    {
        Volatile.Write(ref _requested, 1);
        DispatchUpdate();
    }

    public override void Stop()
    {
        Volatile.Write(ref _requested, 0);
        DispatchUpdate();
    }

    void DispatchUpdate()
    {
        if (Environment.CurrentManagedThreadId == _threadId)
        {
            UpdateTimer();
            return;
        }
        if (!_dispatcher.TryEnqueue(UpdateTimer))
            throw new InvalidOperationException("The UWP animation dispatcher is unavailable.");
    }

    void UpdateTimer()
    {
        if (Volatile.Read(ref _requested) == 0)
        {
            if (_timer is not { } timer)
                return;
            Volatile.Write(ref _timer, null);
            timer.Stop();
            timer.Tick -= OnTick;
            return;
        }

        if (_timer is null)
        {
            if (!SystemEnabled)
            {
                Fire?.Invoke();
                return;
            }

            var timer = _dispatcher.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(1d / Math.Max(MaxFps, 1));
            timer.IsRepeating = true;
            timer.Tick += OnTick;
            Volatile.Write(ref _timer, timer);
            timer.Start();
        }
    }

    void OnTick(DispatcherQueueTimer sender, object args)
    {
        SystemEnabled = _settings.AnimationsEnabled;
        if (SystemEnabled)
            Fire?.Invoke();
    }
}
