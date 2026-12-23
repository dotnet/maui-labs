namespace Microsoft.Maui.DevFlow.Agent.Core;

/// <summary>
/// How far a delta scroll really moved a view, in the same units and with the same sign as the
/// requested <c>deltaX</c>/<c>deltaY</c>. A view that is already at the end of its range in the
/// requested direction reports a movement of zero.
/// </summary>
public readonly record struct ScrollMovement(double DeltaX, double DeltaY)
{
    /// <summary>Movements smaller than this (in the view's units) count as "did not move".</summary>
    public const double Tolerance = 0.5;

    /// <summary>A scroll that was performed but whose movement the backend cannot measure.</summary>
    public static ScrollMovement Unmeasured { get; } = new(0, 0) { IsMeasured = false };

    /// <summary>False when the backend could not tell how far the view moved.</summary>
    public bool IsMeasured { get; init; } = true;

    /// <summary>True when the view moved on at least one axis.</summary>
    public bool Moved => Math.Abs(DeltaX) >= Tolerance || Math.Abs(DeltaY) >= Tolerance;

    /// <summary>How long <see cref="WaitForSettledOffsetAsync"/> waits for an animated scroll at most.</summary>
    public static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(2);

    /// <summary>How often <see cref="WaitForSettledOffsetAsync"/> reads the offset.</summary>
    public static readonly TimeSpan SettlePollInterval = TimeSpan.FromMilliseconds(20);

    /// <summary>
    /// How many readings in a row must be equal before an offset that has not reached its target
    /// counts as settled (the animation was interrupted or superseded).
    /// </summary>
    public const int StableReadings = 5;

    /// <summary>
    /// The offset a native scroll lands on: <paramref name="current"/> plus <paramref name="change"/>,
    /// clamped to the scrollable range [<paramref name="min"/>, <paramref name="max"/>]. A range whose
    /// maximum lies below its minimum (content smaller than the viewport) clamps to the minimum.
    /// </summary>
    public static double ClampOffset(double current, double change, double min, double max)
        => Math.Clamp(current + change, min, Math.Max(min, max));

    /// <summary>
    /// Waits until an animated scroll has settled and returns the offset it settled on, so the reported
    /// movement is the one the view completed rather than the target it was given. The scroll counts as
    /// settled when the offset reaches the target, or when it has not changed for
    /// <see cref="StableReadings"/> readings in a row (the animation was interrupted or superseded), or
    /// after <see cref="SettleTimeout"/>; in every case the offset read last is returned.
    /// </summary>
    /// <param name="readOffset">Reads the view's current offset; called on the caller's (UI) thread.</param>
    /// <param name="targetX">The horizontal offset the scroll was asked to reach.</param>
    /// <param name="targetY">The vertical offset the scroll was asked to reach.</param>
    /// <param name="delay">Waits between two readings; <see cref="Task.Delay(TimeSpan)"/> when null.</param>
    /// <param name="timeout">The longest wait; <see cref="SettleTimeout"/> when null.</param>
    public static async Task<(double X, double Y)> WaitForSettledOffsetAsync(
        Func<(double X, double Y)> readOffset,
        double targetX,
        double targetY,
        Func<TimeSpan, Task>? delay = null,
        TimeSpan? timeout = null)
    {
        delay ??= Task.Delay;
        var maxReadings = Math.Max(1, (int)Math.Ceiling((timeout ?? SettleTimeout).TotalMilliseconds / SettlePollInterval.TotalMilliseconds));

        var last = readOffset();
        var unchanged = 0;
        for (var reading = 0; reading < maxReadings; reading++)
        {
            if (Math.Abs(last.X - targetX) < Tolerance && Math.Abs(last.Y - targetY) < Tolerance)
                return last;

            await delay(SettlePollInterval);
            var next = readOffset();
            unchanged = Math.Abs(next.X - last.X) < Tolerance && Math.Abs(next.Y - last.Y) < Tolerance
                ? unchanged + 1
                : 0;
            last = next;
            if (unchanged >= StableReadings)
                return last;
        }
        return last;
    }
}
