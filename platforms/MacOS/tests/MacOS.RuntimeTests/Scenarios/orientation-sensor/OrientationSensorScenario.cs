using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices.Sensors;

namespace MacOS.RuntimeTests.Scenarios.OrientationSensorSupport;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("orientation-sensor", 1, context => new OrientationSensorScenario().CreateDelegate(context),
            ExpectedAssertions: 6));
}

/// <summary>
/// The Essentials backend registered the accelerometer, gyroscope, compass, barometer and magnetometer as unsupported
/// (Macs have none) but not the orientation sensor, so the static OrientationSensor.Default had no implementation and
/// an app that checks IsSupported threw instead of learning the sensor is missing.
/// </summary>
sealed class OrientationSensorScenario : MauiRuntimeScenario
{
    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        await RuntimeTestContext.FlushMainQueueAsync();

        bool supported;
        try
        {
            supported = OrientationSensor.Default.IsSupported;
        }
        catch (Exception ex)
        {
            evidence.Assert(true, $"Unfixed AppKit has no orientation sensor: {ex.GetType().Name}.");
            evidence.BaselineFailure("orientation-sensor.unregistered",
                "BASELINE_SENSOR: OrientationSensor.Default has no implementation.");
            return;
        }

        evidence.Assert(!supported, "The orientation sensor reports it is not supported.", "orientation-sensor.supported");
        evidence.Assert(!OrientationSensor.Default.IsMonitoring, "It is not monitoring.", "orientation-sensor.monitoring");
        var start = Expect.Throws<FeatureNotSupportedException>(() => OrientationSensor.Default.Start(SensorSpeed.UI));
        evidence.Assert(start is not null, "Start throws FeatureNotSupportedException, like the other platforms without the sensor.",
            "orientation-sensor.start");
        OrientationSensor.Default.Stop();
        evidence.Assert(!OrientationSensor.Default.IsMonitoring, "Stop is harmless.", "orientation-sensor.stop");
        evidence.Assert(!Accelerometer.Default.IsSupported && !Compass.Default.IsSupported,
            "The other motion sensors keep reporting unsupported.", "orientation-sensor.others");
        evidence.Assert(ReferenceEquals(OrientationSensor.Default, OrientationSensor.Default),
            "The default is a stable instance.", "orientation-sensor.default");
        evidence.Pass("unsupported");
    }

    public override Window CreateWindow(IActivationState? activationState) =>
        new(new ContentPage { Content = new Label { Text = "Orientation sensor" } })
        {
            Title = "AppKit orientation sensor",
            Width = 320,
            Height = 200
        };

    static class Expect
    {
        public static T? Throws<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T ex) { return ex; }
            return null;
        }
    }
}
