using System.Runtime.CompilerServices;
using CoreFoundation;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Platforms.MacOS.Platform;

namespace MacOS.RuntimeTests.Scenarios.DispatcherTimerSupport;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("dispatcher-timer", 4, context => new DispatcherTimerScenario().CreateDelegate(context),
            ExpectedAssertions: 11));
}

/// <summary>
/// A timer that doesn't repeat was stopped after its Tick handler returned, so a handler that started it again
/// (a clock that sets its next tick from the one firing) had its restart undone at once and the timer went quiet.
/// </summary>
sealed class DispatcherTimerScenario : MauiRuntimeScenario
{
    static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(50);
    /// <summary>How long a tick that should come is waited for.</summary>
    static readonly TimeSpan Deadline = TimeSpan.FromSeconds(2);
    /// <summary>How long a tick that shouldn't come is watched for: several intervals.</summary>
    static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(400);

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        await RuntimeTestContext.FlushMainQueueAsync();

        await OneShotAsync(evidence, window.Dispatcher);
        if (!await RestartInTickAsync(evidence, window.Dispatcher))
            return;
        await StartInTickAsync(evidence, window.Dispatcher);
        await RepeatingAsync(evidence, window.Dispatcher);
    }

    static async Task OneShotAsync(RuntimeTestContext evidence, IDispatcher dispatcher)
    {
        var timer = dispatcher.CreateTimer();
        evidence.Assert(timer is MacOSDispatcherTimer, "The window's dispatcher creates the AppKit timer.", "dispatcher-timer.type");
        var ticks = new TickCounter(timer, 1);
        timer.Interval = Interval;
        timer.IsRepeating = false;
        timer.Start();

        var ticked = await WaitAsync(ticks.Reached, Deadline);
        evidence.Assert(ticked, "A one-shot timer ticks.", "dispatcher-timer.one-shot-tick");
        await DelayAsync(Quiet);
        evidence.Assert(ticks.Count == 1, $"It ticks once ({ticks.Count}).", "dispatcher-timer.one-shot-once");
        evidence.Assert(!timer.IsRunning, "It is no longer running.", "dispatcher-timer.one-shot-stopped");
        timer.Stop();
        evidence.Pass("one-shot");
    }

    static async Task<bool> RestartInTickAsync(RuntimeTestContext evidence, IDispatcher dispatcher)
    {
        var timer = dispatcher.CreateTimer();
        timer.Interval = Interval;
        timer.IsRepeating = false;
        var runningAfterRestart = false;
        var ticks = new TickCounter(timer, 2, count =>
        {
            if (count == 1)
            {
                timer.Stop();
                timer.Start();
                runningAfterRestart = timer.IsRunning;
            }
        });
        timer.Start();

        var second = await WaitAsync(ticks.Reached, Deadline);
        if (!second)
        {
            evidence.Assert(ticks.Count == 1, $"Unfixed AppKit dropped the restart made in the first Tick ({ticks.Count} tick).");
            timer.Stop();
            evidence.BaselineFailure("dispatcher-timer.restart-lost",
                "BASELINE_TIMER: a non-repeating timer restarted from its own Tick never ticked again.");
            return false;
        }

        evidence.Assert(runningAfterRestart, "Stop and Start inside Tick leave it running.", "dispatcher-timer.restart-running");
        evidence.Assert(second, "The restarted timer ticks again.", "dispatcher-timer.restart-tick");
        await DelayAsync(Quiet);
        evidence.Assert(ticks.Count == 2 && !timer.IsRunning, $"Not restarted again, it stops after that tick ({ticks.Count}).",
            "dispatcher-timer.restart-stopped");
        timer.Stop();
        evidence.Pass("restart-in-tick");
        return true;
    }

    static async Task StartInTickAsync(RuntimeTestContext evidence, IDispatcher dispatcher)
    {
        var timer = dispatcher.CreateTimer();
        timer.Interval = Interval;
        timer.IsRepeating = false;
        var ticks = new TickCounter(timer, 2, count =>
        {
            if (count == 1)
                timer.Start();
        });
        timer.Start();

        var second = await WaitAsync(ticks.Reached, Deadline);
        evidence.Assert(second, "Start alone inside Tick starts it again: it had already stopped.", "dispatcher-timer.start-tick");
        await DelayAsync(Quiet);
        evidence.Assert(ticks.Count == 2 && !timer.IsRunning, $"It stops after the second tick ({ticks.Count}).",
            "dispatcher-timer.start-stopped");
        timer.Stop();
        evidence.Pass("start-in-tick");
    }

    static async Task RepeatingAsync(RuntimeTestContext evidence, IDispatcher dispatcher)
    {
        var timer = dispatcher.CreateTimer();
        timer.Interval = Interval;
        var ticks = new TickCounter(timer, 3, count =>
        {
            if (count == 3)
                timer.Stop();
        });
        timer.Start();

        var third = await WaitAsync(ticks.Reached, Deadline);
        evidence.Assert(third, "A repeating timer keeps ticking.", "dispatcher-timer.repeating-ticks");
        await DelayAsync(Quiet);
        evidence.Assert(ticks.Count == 3 && !timer.IsRunning, $"Stop inside Tick stops it ({ticks.Count}).",
            "dispatcher-timer.repeating-stopped");
        timer.Stop();
        evidence.Pass("repeating");
    }

    /// <summary>
    /// Whether <paramref name="task"/> completes within <paramref name="timeout"/>. Ticks and the timeout both land on
    /// AppKit's thread, and the fixture resumes there, since there is no synchronization context to bring it back.
    /// </summary>
    static Task<bool> WaitAsync(Task task, TimeSpan timeout)
    {
        var result = new TaskCompletionSource<bool>();
        task.ContinueWith(_ => result.TrySetResult(true), TaskContinuationOptions.ExecuteSynchronously);
        DispatchQueue.MainQueue.DispatchAfter(new DispatchTime(DispatchTime.Now, timeout), () => result.TrySetResult(false));
        return result.Task;
    }

    static Task DelayAsync(TimeSpan delay)
    {
        var result = new TaskCompletionSource();
        DispatchQueue.MainQueue.DispatchAfter(new DispatchTime(DispatchTime.Now, delay), () => result.TrySetResult());
        return result.Task;
    }

    public override Window CreateWindow(IActivationState? activationState) =>
        new(new ContentPage { Content = new Label { Text = "Dispatcher timer" } })
        {
            Title = "AppKit dispatcher timer",
            Width = 320,
            Height = 200
        };

    /// <summary>Counts a timer's ticks, runs <paramref name="onTick"/> inside each, and completes once there are <paramref name="target"/>.</summary>
    sealed class TickCounter
    {
        readonly TaskCompletionSource reached = new();

        public TickCounter(IDispatcherTimer timer, int target, Action<int>? onTick = null)
        {
            timer.Tick += (_, _) =>
            {
                Count++;
                onTick?.Invoke(Count);
                if (Count == target)
                    reached.TrySetResult();
            };
        }

        public int Count { get; private set; }

        public Task Reached => reached.Task;
    }
}
