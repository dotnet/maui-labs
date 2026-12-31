using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

[Collection("GTK runtime")]
public class RadioButtonUngroupedTests
{
	[GtkRuntimeFact]
	public void SiblingRadios_NativeFocusTraversalSelectsNextMember()
	{
		VerifyNativeFocusTraversal(namedGroup: false);
	}

	[GtkRuntimeFact]
	public void NamedGroup_LeaderDepartureAndNewJoin_PreservesNativeFocusTraversal()
	{
		VerifyNativeFocusTraversal(namedGroup: true);
	}

	static void VerifyNativeFocusTraversal(bool namedGroup)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var group = namedGroup ? $"group-{Guid.NewGuid():N}" : null;
		var leader = new RadioButton { Content = "Leader", GroupName = group };
		var first = new RadioButton { Content = "First", GroupName = group, IsChecked = true };
		var second = new RadioButton { Content = "Second", GroupName = group };
		var layout = new VerticalStackLayout { Children = { leader, first } };
		using var native = (Gtk.Widget)layout.ToPlatform(new GtkMauiContext(app.Services));
		using var window = Gtk.Window.New();
		try
		{
			if (namedGroup)
				leader.GroupName = "departed-" + group;
			layout.Children.Add(second);
			((IView)layout).Measure(320, 240);
			((IView)layout).Arrange(new Microsoft.Maui.Graphics.Rect(0, 0, 320, 240));
			window.SetChild(native);
			window.SetDefaultSize(320, 240);
			window.Present();
			var firstNative = Assert.IsType<Gtk.CheckButton>(first.Handler!.PlatformView);
			var secondNative = Assert.IsType<Gtk.CheckButton>(second.Handler!.PlatformView);
			var timer = System.Diagnostics.Stopwatch.StartNew();
			while (!secondNative.GetMapped() && timer.Elapsed < TimeSpan.FromSeconds(10))
				GLib.MainContext.Default().Iteration(false);
			Assert.True(secondNative.GetMapped());
			Assert.True(firstNative.GrabFocus());
			Assert.True(firstNative.ChildFocus(Gtk.DirectionType.Down));
			Assert.Equal(secondNative, window.GetFocus());
			Assert.True(secondNative.GetActive());
			Assert.True(second.IsChecked);
			Assert.False(first.IsChecked);
		}
		finally
		{
			window.SetChild(null);
			layout.DisconnectHandlers();
			window.Destroy();
		}
	}

	[GtkRuntimeFact]
	public void UngroupedSiblings_UseRadioIndicators_AndRemainExclusive()
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var first = new RadioButton { Content = "First", IsChecked = true };
		var second = new RadioButton { Content = "Second" };
		var layout = new VerticalStackLayout { Children = { first, second } };
		_ = layout.ToPlatform(new GtkMauiContext(app.Services));
		try
		{
			var firstNative = Assert.IsType<Gtk.CheckButton>(first.Handler!.PlatformView);
			var secondNative = Assert.IsType<Gtk.CheckButton>(second.Handler!.PlatformView);
			Assert.Equal("radio", firstNative.GetFirstChild()?.GetCssName());
			Assert.Equal("radio", secondNative.GetFirstChild()?.GetCssName());
			secondNative.SetActive(true);
			Assert.True(second.IsChecked);
			Assert.False(first.IsChecked);
			Assert.False(firstNative.GetActive());
		}
		finally
		{
			layout.DisconnectHandlers();
		}
	}

	[GtkRuntimeFact]
	public void ChangingLeaderToUngrouped_DoesNotUncheckFormerGroup()
	{
		VerifyChangingGroup(leaderLeaves: true);
	}

	[GtkRuntimeFact]
	public void ChangingMemberToUngrouped_DoesNotUncheckFormerGroup()
	{
		VerifyChangingGroup(leaderLeaves: false);
	}

	static void VerifyChangingGroup(bool leaderLeaves)
	{
		Gtk.Module.Initialize();
		Gtk.Functions.Init();
		using var app = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<Application>().Build();
		var group = $"group-{Guid.NewGuid():N}";
		var leader = new RadioButton { Content = "Leader", GroupName = group };
		var member = new RadioButton { Content = "Member", GroupName = group };
		var layout = new VerticalStackLayout { Children = { leader, member } };
		_ = layout.ToPlatform(new GtkMauiContext(app.Services));
		try
		{
			var leaderNative = Assert.IsType<Gtk.CheckButton>(leader.Handler!.PlatformView);
			var memberNative = Assert.IsType<Gtk.CheckButton>(member.Handler!.PlatformView);
			memberNative.SetActive(true);
			Assert.True(member.IsChecked);
			Assert.False(leader.IsChecked);

			(leaderLeaves ? leader : member).GroupName = null;
			Assert.True(member.IsChecked);
			leaderNative.SetActive(true);

			Assert.True(leader.IsChecked);
			Assert.True(member.IsChecked);
			Assert.True(leaderNative.GetActive());
			Assert.True(memberNative.GetActive());
		}
		finally
		{
			layout.DisconnectHandlers();
		}
	}
}
