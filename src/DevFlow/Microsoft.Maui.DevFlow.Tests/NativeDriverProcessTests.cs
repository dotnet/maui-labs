using System.Diagnostics;
using Microsoft.Maui.DevFlow.Driver;

namespace Microsoft.Maui.DevFlow.Tests;

public class NativeDriverProcessTests
{
    [Theory]
    [InlineData("recording with spaces.mov")]
    [InlineData("recording\" -i other-input \"quoted.mov")]
    [InlineData("recording\\trailing\\")]
    [InlineData("recording; $(unwanted-command) & output.mov")]
    [InlineData("recording-\u00e9.mov")]
    public void RecordingProcessStartInfo_OutputPath_RemainsOneArgument(string path)
    {
        AssertArguments(
            iOSSimulatorAppDriver.CreateSimctlProcessStartInfo("io", "device", "recordVideo", "--codec", "h264", path),
            "xcrun", ["simctl", "io", "device", "recordVideo", "--codec", "h264", path]);
        AssertArguments(
            MacCatalystAppDriver.CreateRecordingProcessStartInfo(42, path),
            "screencapture", ["-v", "-l", "42", path]);
        AssertArguments(
            LinuxAppDriver.CreateRecordingProcessStartInfo("x11grab", ":0", path, 30),
            "ffmpeg", ["-f", "x11grab", "-framerate", "30", "-t", "30", "-i", ":0", "-y", path]);
    }

    [Fact]
    public void SimulatorProcessStartInfo_DeviceAndBundle_RemainSeparateArguments()
    {
        const string device = "device\" other-device \"";
        const string bundle = "com.example.app other.bundle";

        AssertArguments(
            iOSSimulatorAppDriver.CreateSimctlProcessStartInfo("privacy", device, "grant", "camera", bundle),
            "xcrun", ["simctl", "privacy", device, "grant", "camera", bundle]);
        AssertArguments(
            iOSSimulatorAppDriver.CreateSimctlProcessStartInfo("privacy", device, "reset", "all"),
            "xcrun", ["simctl", "privacy", device, "reset", "all"]);
        AssertArguments(
            iOSSimulatorAppDriver.CreateAppleIdbProcessStartInfo("accessibility", device),
            "apple", ["simulator", "idb", "accessibility", device]);
        AssertArguments(
            iOSSimulatorAppDriver.CreateAppleIdbProcessStartInfo("tap", device, "12", "34"),
            "apple", ["simulator", "idb", "tap", device, "12", "34"]);
    }

    [Theory]
    [InlineData("x11grab", ":0 -i other-input")]
    [InlineData("pipewire", "0")]
    public void LinuxRecordingProcessStartInfo_CaptureInput_RemainsOneArgument(string format, string input)
    {
        AssertArguments(
            LinuxAppDriver.CreateRecordingProcessStartInfo(format, input, "output.mp4", 45),
            "ffmpeg", ["-f", format, "-framerate", "30", "-t", "45", "-i", input, "-y", "output.mp4"]);
    }

    [Theory]
    [InlineData("My app\" -f other \"")]
    [InlineData("-x --ignored")]
    [InlineData("app.*")]
    public void LinuxProcessLookupStartInfo_AppName_RemainsOnePattern(string appName)
    {
        AssertArguments(
            LinuxAppDriver.CreateProcessLookupStartInfo(appName),
            "pgrep", ["-f", "--", appName]);
    }

    private static void AssertArguments(ProcessStartInfo startInfo, string executable, string[] arguments)
    {
        Assert.Equal(executable, startInfo.FileName);
        Assert.False(startInfo.UseShellExecute);
        Assert.Empty(startInfo.Arguments);
        Assert.Equal(arguments, startInfo.ArgumentList);
    }
}
