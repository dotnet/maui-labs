namespace Microsoft.Maui.Platforms.MacOS.Tests;

// The official build runs these tests on Windows, where Path APIs turn "/Users/me" into "C:\Users\me".
// Code that only runs on macOS and works with POSIX paths is tested on macOS and Linux hosts only.
internal sealed class PosixPathFactAttribute : FactAttribute
{
    public PosixPathFactAttribute()
    {
        if (OperatingSystem.IsWindows())
            Skip = PosixPaths.SkipReason;
    }
}

internal sealed class PosixPathTheoryAttribute : TheoryAttribute
{
    public PosixPathTheoryAttribute()
    {
        if (OperatingSystem.IsWindows())
            Skip = PosixPaths.SkipReason;
    }
}

static class PosixPaths
{
    public const string SkipReason = "Requires POSIX file system paths (macOS or Linux).";
}
