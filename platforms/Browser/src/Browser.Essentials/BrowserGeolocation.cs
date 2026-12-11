using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices.Sensors;

namespace Microsoft.Maui.Platforms.Browser.Essentials;

/// <summary>Geolocation backed by navigator.geolocation (permission-prompted by the browser).</summary>
[SupportedOSPlatform("browser")]
public class BrowserGeolocation : IGeolocation
{
	readonly object watchLock = new();
	Location? lastKnownLocation;
	ForegroundWatch? watch;

	public bool IsListeningForeground
	{
		get
		{
			lock (watchLock)
				return watch?.Id >= 0;
		}
	}

	// Browsers only reveal permission state at request time; assume available.
	public bool IsEnabled => true;

	public event EventHandler<GeolocationLocationChangedEventArgs>? LocationChanged;

	public event EventHandler<GeolocationListeningFailedEventArgs>? ListeningFailed;

	public Task<Location?> GetLastKnownLocationAsync() => Task.FromResult(lastKnownLocation);

	public async Task<Location?> GetLocationAsync(GeolocationRequest request, CancellationToken cancelToken = default)
	{
		await BrowserEssentials.WhenInitializedAsync().ConfigureAwait(false);
		cancelToken.ThrowIfCancellationRequested();
		try
		{
			var positionTask = BrowserEssentialsInterop.GeoGetCurrentPosition(
				UseHighAccuracy(request), request.Timeout.TotalMilliseconds);
			string json;
			try
			{
				json = await positionTask.WaitAsync(cancelToken).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (cancelToken.IsCancellationRequested)
			{
				// The browser cannot cancel getCurrentPosition; observe a late rejection.
				_ = positionTask.ContinueWith(static task => _ = task.Exception, CancellationToken.None,
					TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
				throw;
			}

			var location = ParseLocation(json);
			cancelToken.ThrowIfCancellationRequested();
			return lastKnownLocation = location;
		}
		catch (Exception ex) when (ex.Message.Contains("permission", StringComparison.OrdinalIgnoreCase))
		{
			throw new PermissionException("Geolocation permission was denied by the user or browser policy.");
		}
		catch (Exception ex) when (ex.Message.Contains("unsupported", StringComparison.OrdinalIgnoreCase))
		{
			throw new FeatureNotSupportedException("Geolocation is not supported by this browser.");
		}
	}

	public async Task<bool> StartListeningForegroundAsync(GeolocationListeningRequest request)
	{
		ArgumentNullException.ThrowIfNull(request);
		await BrowserEssentials.WhenInitializedAsync().ConfigureAwait(false);
		var current = new ForegroundWatch();
		lock (watchLock)
		{
			if (watch is not null)
				throw new InvalidOperationException("Already listening for location changes.");
			watch = current;
		}

		int id;
		try
		{
			id = BrowserEssentialsInterop.GeoWatchStart(
				request.DesiredAccuracy is GeolocationAccuracy.Best or GeolocationAccuracy.High,
				json => OnWatchPosition(current, json),
				error => OnWatchError(current, error));
		}
		catch
		{
			lock (watchLock)
			{
				if (watch == current)
					watch = null;
			}
			throw;
		}

		GeolocationError? pendingError = null;
		lock (watchLock)
		{
			if (watch == current)
			{
				pendingError = current.PendingError;
				if (id >= 0 && pendingError is null)
				{
					current.Id = id;
					return true;
				}
				watch = null;
			}
		}

		// Stop or failure may have arrived before the browser supplied the watch ID.
		if (id >= 0)
			BrowserEssentialsInterop.GeoWatchStop(id);
		else
			throw new FeatureNotSupportedException("Geolocation is not supported by this browser.");
		if (pendingError is { } error)
			RaiseListeningFailed(error);
		return false;
	}

	public void StopListeningForeground()
	{
		int? id;
		lock (watchLock)
		{
			id = watch?.Id;
			watch = null;
		}
		if (id is int activeId)
			BrowserEssentialsInterop.GeoWatchStop(activeId);
	}

	void OnWatchPosition(ForegroundWatch current, string json)
	{
		Location location;
		lock (watchLock)
		{
			if (watch != current || current.PendingError is not null)
				return;
			lastKnownLocation = location = ParseLocation(json);
		}

		LocationChanged?.Invoke(this, new GeolocationLocationChangedEventArgs(location));
	}

	void OnWatchError(ForegroundWatch current, int errorCode)
	{
		var error = errorCode == 1 ? GeolocationError.Unauthorized : GeolocationError.PositionUnavailable;
		int id;
		lock (watchLock)
		{
			if (watch != current)
				return;
			if (current.Id is not int activeId)
			{
				current.PendingError ??= error;
				return;
			}
			id = activeId;
			watch = null;
		}

		BrowserEssentialsInterop.GeoWatchStop(id);
		RaiseListeningFailed(error);
	}

	void RaiseListeningFailed(GeolocationError error) =>
		ListeningFailed?.Invoke(this, new GeolocationListeningFailedEventArgs(error));

	sealed class ForegroundWatch
	{
		public int? Id { get; set; }
		public GeolocationError? PendingError { get; set; }
	}

	static bool UseHighAccuracy(GeolocationRequest request) =>
		request.DesiredAccuracy is GeolocationAccuracy.Best or GeolocationAccuracy.High;

	static Location ParseLocation(string json)
	{
		using var doc = JsonDocument.Parse(json);
		var root = doc.RootElement;
		var location = new Location(
			root.GetProperty("latitude").GetDouble(),
			root.GetProperty("longitude").GetDouble())
		{
			Accuracy = GetNullableDouble(root, "accuracy"),
			Altitude = GetNullableDouble(root, "altitude"),
			VerticalAccuracy = GetNullableDouble(root, "altitudeAccuracy"),
			Course = GetNullableDouble(root, "heading"),
			Speed = GetNullableDouble(root, "speed"),
			Timestamp = DateTimeOffset.FromUnixTimeMilliseconds((long)root.GetProperty("timestamp").GetDouble()),
		};
		return location;
	}

	static double? GetNullableDouble(JsonElement element, string name) =>
		element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
			? value.GetDouble()
			: null;
}
