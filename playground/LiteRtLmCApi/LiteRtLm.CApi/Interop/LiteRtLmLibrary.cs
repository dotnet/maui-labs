namespace LiteRtLm.CApi.Interop;

/// <summary>Checks once, on first use, that the loaded library's C API version matches these declarations.</summary>
internal static class LiteRtLmLibrary
{
	private static readonly Lazy<Version> s_version = new(LoadAndCheck);

	/// <summary>The C API version of the loaded library.</summary>
	internal static Version ApiVersion => s_version.Value;

	internal static void EnsureLoaded() => _ = s_version.Value;

	private static unsafe Version LoadAndCheck()
	{
		LiteRtLmNative.Check(LiteRtLmNative.GetApiVersion(out var major, out var minor, out var patch), "litert_lm_get_api_version");
		var version = new Version(major, minor, patch);
		// A different major version is ABI-incompatible; an older minor version may lack declared functions.
		if (major != LiteRtLmNative.ExpectedMajor || minor < LiteRtLmNative.ExpectedMinor)
			throw new PlatformNotSupportedException(
				$"The loaded LiteRT-LM library implements C API {version}; this client needs {LiteRtLmNative.ExpectedMajor}.{LiteRtLmNative.ExpectedMinor} or a later minor version.");

		if (Environment.GetEnvironmentVariable("LITERTLM_LOG") is not { Length: > 0 })
			LiteRtLmNative.SetMinLogLevel(LogSeverity.Error);
		return version;
	}
}

/// <summary>Creates standard exceptions for failed C API calls; the native status is in <c>Data["LiteRtLmStatusCode"]</c>.</summary>
internal static class LiteRtLmException
{
	internal static unsafe Exception FromLastError(Status status, string function)
	{
		var message = LiteRtLmNative.ReadString(LiteRtLmNative.GetLastErrorMessage());
		return Create($"LiteRT-LM {function} failed ({status}){(string.IsNullOrEmpty(message) ? "." : $": {message}")}", status);
	}

	internal static Exception Create(string message, Status status, Exception? inner = null)
	{
		Exception exception = status == Status.Cancelled
			? new OperationCanceledException(message, inner)
			: new InvalidOperationException(message, inner);
		exception.Data["LiteRtLmStatusCode"] = (int)status;
		return exception;
	}
}
