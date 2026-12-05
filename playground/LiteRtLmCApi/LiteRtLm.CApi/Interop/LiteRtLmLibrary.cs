using System.Reflection;
using System.Runtime.InteropServices;

namespace LiteRtLm.CApi.Interop;

/// <summary>Loads the native library once and checks that its C API version matches these declarations.</summary>
internal static class LiteRtLmLibrary
{
	private static readonly Lazy<Version> s_version = new(LoadAndCheck);

	/// <summary>The C API version of the loaded library.</summary>
	internal static Version ApiVersion => s_version.Value;

	internal static void EnsureLoaded() => _ = s_version.Value;

	static LiteRtLmLibrary()
	{
		// LITERTLM_LIBRARY overrides the library path (spike convenience). The Apple xcframeworks ship the
		// library under other names: CLiteRTLM.framework on iOS and libCLiteRTLM_mac.dylib on macOS.
		NativeLibrary.SetDllImportResolver(typeof(LiteRtLmLibrary).Assembly, Resolve);
	}

	private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
	{
		if (name != LiteRtLmNative.Library)
			return 0;
		if (Environment.GetEnvironmentVariable("LITERTLM_LIBRARY") is { Length: > 0 } path)
			return NativeLibrary.Load(path);
		if (OperatingSystem.IsIOS() || OperatingSystem.IsTvOS() || OperatingSystem.IsMacCatalyst())
			return NativeLibrary.TryLoad("@rpath/CLiteRTLM.framework/CLiteRTLM", out var handle) ? handle : 0;
		return 0;
	}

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

/// <summary>A failed LiteRT-LM C API call, with the library's status code and message.</summary>
public sealed class LiteRtLmException : InvalidOperationException
{
	internal LiteRtLmException(string message, int status) : base(message) => StatusCode = status;

	/// <summary>The <c>LiteRtLmStatusCode</c> the call returned.</summary>
	public int StatusCode { get; }

	internal static unsafe Exception FromLastError(Status status, string function)
	{
		var message = LiteRtLmNative.ReadString(LiteRtLmNative.GetLastErrorMessage());
		var text = $"LiteRT-LM {function} failed ({status}){(string.IsNullOrEmpty(message) ? "." : $": {message}")}";
		return status == Status.Cancelled ? new OperationCanceledException(text) : new LiteRtLmException(text, (int)status);
	}
}
