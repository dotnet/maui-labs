#if NET11_0_OR_GREATER
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Hosting;
using System.Reflection;

namespace Essentials.Tests;

public class PermissionsTests
{
	[Fact]
	public async Task NetworkStateAndMaps_AreUngated()
	{
		using var app = MauiApp.CreateBuilder().AddLinuxGtk4Essentials().Build();

		Assert.Equal(PermissionStatus.Granted, await Permissions.CheckStatusAsync<Permissions.NetworkState>());
		Assert.Equal(PermissionStatus.Granted, await Permissions.RequestAsync<Permissions.NetworkState>());
		Assert.False(Permissions.ShouldShowRationale<Permissions.NetworkState>());
		Assert.Equal(PermissionStatus.Granted, await Permissions.CheckStatusAsync<Permissions.Maps>());
		Assert.Equal(PermissionStatus.Granted, await Permissions.RequestAsync<Permissions.Maps>());
		Assert.False(Permissions.ShouldShowRationale<Permissions.Maps>());
	}

	[Fact]
	public async Task StaticPermissions_UseLinuxProvider_AndPreserveCustomPermissions()
	{
		using var app = MauiApp.CreateBuilder().AddLinuxGtk4Essentials().Build();

		Assert.Equal(PermissionStatus.Granted, await Permissions.CheckStatusAsync<Permissions.Battery>());
		Assert.Equal(PermissionStatus.Granted, await Permissions.RequestAsync<Permissions.Battery>());
		Assert.Equal(PermissionStatus.Unknown, await Permissions.CheckStatusAsync<Permissions.Camera>());
		Assert.Equal(PermissionStatus.Unknown, await Permissions.RequestAsync<Permissions.Camera>());
		Assert.False(Permissions.ShouldShowRationale<Permissions.Camera>());
		Assert.Equal(PermissionStatus.Restricted, await Permissions.CheckStatusAsync<CustomPermission>());
		Assert.Equal(PermissionStatus.Denied, await Permissions.RequestAsync<CustomPermission>());
		Assert.True(Permissions.ShouldShowRationale<CustomPermission>());
	}

	[Fact]
	public async Task AllStandardPermissions_AreQueryableWithoutThrowing()
	{
		using var app = MauiApp.CreateBuilder().AddLinuxGtk4Essentials().Build();
		var check = typeof(Permissions).GetMethod(nameof(Permissions.CheckStatusAsync))!;
		var request = typeof(Permissions).GetMethod(nameof(Permissions.RequestAsync))!;
		var rationale = typeof(Permissions).GetMethod(nameof(Permissions.ShouldShowRationale))!;
		var types = typeof(Permissions).GetNestedTypes(BindingFlags.Public)
			.Where(t => !t.IsAbstract && typeof(Permissions.BasePlatformPermission).IsAssignableFrom(t));

		foreach (var type in types)
		{
			await (Task<PermissionStatus>)check.MakeGenericMethod(type).Invoke(null, null)!;
			await (Task<PermissionStatus>)request.MakeGenericMethod(type).Invoke(null, null)!;
			Assert.False((bool)rationale.MakeGenericMethod(type).Invoke(null, null)!);
		}
	}

	public class CustomPermission : Permissions.BasePermission
	{
		public override Task<PermissionStatus> CheckStatusAsync() => Task.FromResult(PermissionStatus.Restricted);
		public override Task<PermissionStatus> RequestAsync() => Task.FromResult(PermissionStatus.Denied);
		public override bool ShouldShowRationale() => true;
		public override void EnsureDeclared() { }
	}
}
#endif
