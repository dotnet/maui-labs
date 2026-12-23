using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Storage;
using Microsoft.Maui.Platforms.Windows.WPF.Essentials;

namespace Essentials.Tests;

public sealed class ShareTests
{
	[Fact]
	public async Task FileRequest_ShowsShareUIWithFileAndTitle()
	{
		var ui = new RecordingShareUI();
		var share = new WPFShare(ui);

		await share.RequestAsync(new ShareFileRequest("Report", new ShareFile(@"C:\temp\report.txt")));

		Assert.Equal("Report", ui.Title);
		Assert.Equal([@"C:\temp\report.txt"], ui.Paths);
	}

	[Fact]
	public async Task MultipleFilesRequest_WithoutTitle_UsesFirstFileName()
	{
		var ui = new RecordingShareUI();
		var share = new WPFShare(ui);

		await share.RequestAsync(new ShareMultipleFilesRequest(
			[new ShareFile(@"C:\temp\a.png"), new ShareFile(@"C:\temp\b.png")]));

		Assert.Equal("a.png", ui.Title);
		Assert.Equal([@"C:\temp\a.png", @"C:\temp\b.png"], ui.Paths);
	}

	[Fact]
	public void Show_RefusesAnOwnerThatClosedWhileFilesWereResolved()
	{
		Exception? failure = null;
		var thread = new Thread(() =>
		{
			try
			{
				var window = new System.Windows.Window { Width = 100, Height = 100, ShowInTaskbar = false };
				var hwnd = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
				var source = System.Windows.Interop.HwndSource.FromHwnd(hwnd);
				window.Close();

				Assert.Throws<InvalidOperationException>(() => WindowsShareUI.Show(source, "t", []));
				Assert.False(PendingShareRequests.IsPending(hwnd));
			}
			catch (Exception ex)
			{
				failure = ex;
			}
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		thread.Join();
		Assert.Null(failure);
	}

	[Fact]
	public void PendingRequest_IsReleasedWhenItsWindowCloses()
	{
		Exception? failure = null;
		var thread = new Thread(() =>
		{
			try
			{
				var window = new System.Windows.Window { Width = 100, Height = 100, ShowInTaskbar = false };
				var hwnd = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
				var released = 0;
				PendingShareRequests.Set(System.Windows.Interop.HwndSource.FromHwnd(hwnd), () => released++);
				Assert.True(PendingShareRequests.IsPending(hwnd));

				window.Close();

				Assert.False(PendingShareRequests.IsPending(hwnd));
				Assert.Equal(1, released);
			}
			catch (Exception ex)
			{
				failure = ex;
			}
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		thread.Join();
		if (failure != null)
			System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
	}

	sealed class RecordingShareUI : IWpfShareUI
	{
		public string? Title { get; private set; }
		public IReadOnlyList<string>? Paths { get; private set; }

		public Task ShowAsync(string title, IReadOnlyList<string> filePaths)
		{
			Title = title;
			Paths = filePaths;
			return Task.CompletedTask;
		}
	}
}
