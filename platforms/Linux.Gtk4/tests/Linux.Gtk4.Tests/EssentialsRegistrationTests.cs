using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Media;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Devices;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Storage;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Storage;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("MAUI app builder")]
public class EssentialsRegistrationTests
{
	[Fact]
	public void UseMauiAppLinuxGtk4_RegistersEssentialsWithoutExplicitCall()
	{
		var builder = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>();
		Assert.Contains(builder.Services, descriptor => descriptor.ServiceType == typeof(IPreferences));

		using var app = builder.Build();
		Assert.IsType<LinuxPreferences>(app.Services.GetRequiredService<IPreferences>());
		Assert.IsType<LinuxDeviceInfo>(app.Services.GetRequiredService<IDeviceInfo>());
		Assert.IsType<LinuxFileSystem>(app.Services.GetRequiredService<IFileSystem>());
		Assert.StartsWith("Microsoft.Maui.Platforms.Linux.Gtk4.",
			app.Services.GetRequiredService<IAppInfo>().GetType().FullName);
	}

	[Theory]
	[InlineData(true, false)]
	[InlineData(false, true)]
	[InlineData(true, true)]
	public void AddLinuxGtk4Essentials_IsIdempotentAndPreservesOverrides(bool before, bool after)
	{
		var builder = MauiApp.CreateBuilder();
		var earlyOverride = new OverrideScreenshot();
		builder.Services.AddSingleton<IScreenshot>(earlyOverride);
		if (before)
			builder.AddLinuxGtk4Essentials();
		builder.UseMauiAppLinuxGtk4<Application>();
		if (after)
			builder.AddLinuxGtk4Essentials();

		using var provider = builder.Services.BuildServiceProvider();
		Assert.IsType<LinuxPreferences>(Assert.Single(provider.GetServices<IPreferences>()));
		Assert.Same(earlyOverride, Assert.Single(provider.GetServices<IScreenshot>()));

		var lateOverride = new OverrideScreenshot();
		builder.Services.AddSingleton<IScreenshot>(lateOverride);
		using var updatedProvider = builder.Services.BuildServiceProvider();
		Assert.Same(lateOverride, updatedProvider.GetRequiredService<IScreenshot>());
	}

	sealed class OverrideScreenshot : IScreenshot
	{
		public bool IsCaptureSupported => false;

		public Task<IScreenshotResult> CaptureAsync() => throw new NotSupportedException();
	}
}
