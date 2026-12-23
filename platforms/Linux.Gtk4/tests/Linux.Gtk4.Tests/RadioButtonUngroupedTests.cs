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
