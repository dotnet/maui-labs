using System.IO;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Hosting.WPF;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Handlers.WPF;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Windows.WPF;
using Microsoft.Maui.WPF;
using MauiColors = Microsoft.Maui.Graphics.Colors;
using Colors = System.Windows.Media.Colors;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using WBorder = System.Windows.Controls.Border;
using WGrid = System.Windows.Controls.Grid;
using WImage = System.Windows.Controls.Image;
using WTabControl = System.Windows.Controls.TabControl;
using WTabItem = System.Windows.Controls.TabItem;

namespace HandlerTests;

// #961 D27: Shell tabs showed titles only - no icons and no TabBar* colours.
[Collection("Shell handlers")]
public class ShellTabBarAppearanceTests
{
	[Fact]
	public void Tabs_ShowSectionIcons()
	{
		RunShell((shell, handler, tabs) =>
		{
			foreach (var tab in tabs.Items.Cast<WTabItem>())
			{
				Assert.NotNull(tab.HeaderTemplate);
				var header = (System.Windows.Controls.Panel)tab.HeaderTemplate.LoadContent();
				var image = Assert.IsType<WImage>(header.Children[0]);
				Assert.NotNull(image.Source);
				Assert.IsType<string>(tab.Header);
			}
		});
	}

	[Fact]
	public void TabBarColours_PaintBarAndTabs_AndFollowRuntimeChanges()
	{
		RunShell((shell, handler, tabs) =>
		{
			var bar = TabBarBackground(handler);
			Assert.Equal(System.Windows.Visibility.Visible, bar.Visibility);
			Assert.Equal(Colors.Red, ((SolidColorBrush)bar.Background).Color);

			var items = tabs.Items.Cast<WTabItem>().ToArray();
			Assert.True(items[0].IsSelected);
			Assert.Equal(Colors.Blue, ((SolidColorBrush)items[0].Foreground).Color);
			Assert.Equal(Colors.Gray, ((SolidColorBrush)items[1].Foreground).Color);
			// The strip paints the colour once; tabs stay see-through (but hit-testable) so a
			// translucent colour is not doubled under them.
			Assert.All(items, tab => Assert.Equal(Colors.Transparent, ((SolidColorBrush)tab.Background).Color));

			Shell.SetTabBarBackgroundColor(shell, MauiColors.Green);
			Assert.Equal(Color.FromRgb(0, 128, 0), ((SolidColorBrush)bar.Background).Color);

			shell.CurrentItem.CurrentItem = shell.CurrentItem.Items[1];
			handler.UpdateValue(nameof(Shell.CurrentItem));
			Assert.Equal(Colors.Gray, ((SolidColorBrush)items[0].Foreground).Color);
			Assert.Equal(Colors.Blue, ((SolidColorBrush)items[1].Foreground).Color);
		}, colours: true);
	}

	[Fact]
	public void DisabledTab_UsesShellDisabledColour_AndRestoresWhenReenabled()
	{
		RunShell((shell, handler, tabs) =>
		{
			Shell.SetDisabledColor(shell, MauiColors.Orange);
			var items = tabs.Items.Cast<WTabItem>().ToArray();
			var section = (ShellSection)items[1].Tag;

			section.IsEnabled = false;
			Assert.False(items[1].IsEnabled);
			Assert.Equal(Color.FromRgb(255, 165, 0), ((SolidColorBrush)items[1].Foreground).Color);

			section.IsEnabled = true;
			Assert.True(items[1].IsEnabled);
			Assert.Equal(Colors.Gray, ((SolidColorBrush)items[1].Foreground).Color);
		}, colours: true);
	}

	[Fact]
	public void TabBar_WithoutColours_KeepsDefaultTabTemplate()
	{
		RunShell((shell, handler, tabs) =>
		{
			Assert.All(tabs.Items.Cast<WTabItem>(), tab =>
			{
				Assert.Equal(System.Windows.DependencyProperty.UnsetValue, tab.ReadLocalValue(System.Windows.Controls.Control.TemplateProperty));
				Assert.Equal(System.Windows.DependencyProperty.UnsetValue, tab.ReadLocalValue(System.Windows.Controls.Control.ForegroundProperty));
			});
			Assert.Null(TabBarBackground(handler).Background);
		});
	}

	[Fact]
	public void TabBarColours_Cleared_RestoreDefaultTabTemplate()
	{
		RunShell((shell, handler, tabs) =>
		{
			Assert.All(tabs.Items.Cast<WTabItem>(), tab => Assert.NotNull(tab.ReadLocalValue(System.Windows.Controls.Control.TemplateProperty) as System.Windows.Controls.ControlTemplate));
			shell.ClearValue(Shell.TabBarBackgroundColorProperty);
			shell.ClearValue(Shell.TabBarTitleColorProperty);
			shell.ClearValue(Shell.TabBarUnselectedColorProperty);
			Assert.All(tabs.Items.Cast<WTabItem>(), tab =>
			{
				Assert.Equal(System.Windows.DependencyProperty.UnsetValue, tab.ReadLocalValue(System.Windows.Controls.Control.TemplateProperty));
				Assert.NotNull(tab.Template);
			});
		}, colours: true);
	}

	[Fact]
	public void TabBarColour_SetOnCurrentPage_AppliesWithoutNavigation()
	{
		RunShell((shell, handler, tabs) =>
		{
			Shell.SetTabBarBackgroundColor(shell.CurrentPage, MauiColors.Purple);
			Assert.Equal(Color.FromRgb(128, 0, 128), ((SolidColorBrush)TabBarBackground(handler).Background).Color);
		}, colours: true);
	}

	[Fact]
	public void TabBarColour_SetOnShellContent_WinsOverSection()
	{
		RunShell((shell, handler, tabs) =>
		{
			var section = shell.CurrentItem.CurrentItem;
			Shell.SetTabBarBackgroundColor(section, MauiColors.Green);
			Shell.SetTabBarBackgroundColor(section.CurrentItem, MauiColors.Purple);
			Assert.Equal(Color.FromRgb(128, 0, 128), ((SolidColorBrush)TabBarBackground(handler).Background).Color);
		}, colours: true);
	}

	[Fact]
	public void TabBarDisabledColour_AppliesToDisabledTab()
	{
		RunShell((shell, handler, tabs) =>
		{
			var items = tabs.Items.Cast<WTabItem>().ToArray();
			Assert.False(items[1].IsEnabled);
			Assert.Equal(Colors.Orange, ((SolidColorBrush)items[1].Foreground).Color);
		}, colours: true, disableSecond: true);
	}

	// #991 review: Shell icons that are not font/file sources (stream, URI) were dropped.
	[Fact]
	public void Tabs_StreamIcon_LoadsAsynchronously()
	{
		var png = CreatePng();
		RunShell((shell, handler, tabs) =>
		{
			var tab = tabs.Items.Cast<WTabItem>().First();
			var deadline = DateTime.UtcNow.AddSeconds(5);
			while (tab.HeaderTemplate == null && DateTime.UtcNow < deadline)
				PumpDispatcher();
			Assert.NotNull(tab.HeaderTemplate);
			var header = (System.Windows.Controls.Panel)tab.HeaderTemplate.LoadContent();
			var image = Assert.IsType<WImage>(header.Children[0]);
			Assert.Equal(4, Assert.IsAssignableFrom<System.Windows.Media.Imaging.BitmapSource>(image.Source).PixelWidth);
		}, icon: _ => ImageSource.FromStream(() => new MemoryStream(png)));
	}

	// #991 review: a stream that cannot seek (e.g. a network response) must still decode.
	[Fact]
	public void Tabs_NonSeekableStreamIcon_Loads()
	{
		var png = CreatePng();
		RunShell((shell, handler, tabs) =>
		{
			var tab = tabs.Items.Cast<WTabItem>().First();
			WaitForIcon(tab);
			Assert.Equal(4, LoadedIcon(tab).PixelWidth);
		}, icon: _ => ImageSource.FromStream(() => new ForwardOnlyStream(png)));
	}

	// #991 review: file: URIs are UriImageSources whose MAUI loader only speaks HTTP.
	[Fact]
	public void Tabs_FileUriIcon_Loads()
	{
		var path = Path.Combine(Path.GetTempPath(), $"prb-icon-{Guid.NewGuid():N}.png");
		File.WriteAllBytes(path, CreatePng());
		try
		{
			RunShell((shell, handler, tabs) =>
			{
				var tab = tabs.Items.Cast<WTabItem>().First();
				WaitForIcon(tab);
				Assert.Equal(4, LoadedIcon(tab).PixelWidth);
			}, icon: _ => ImageSource.FromUri(new Uri(path)));
		}
		finally
		{
			File.Delete(path);
		}
	}

	// #991 review: every navigation re-maps the tabs; an unchanged streamed icon must neither
	// blank nor load again.
	[Fact]
	public void Tabs_StreamIcon_KeptAcrossNavigation()
	{
		var png = CreatePng();
		var opened = 0;
		RunShell((shell, handler, tabs) =>
		{
			var tab = tabs.Items.Cast<WTabItem>().First();
			WaitForIcon(tab);
			var template = tab.HeaderTemplate;
			var loads = Volatile.Read(ref opened);

			shell.CurrentItem.CurrentItem = shell.CurrentItem.Items[1];
			handler.UpdateValue(nameof(Shell.CurrentItem));
			Assert.Same(template, tab.HeaderTemplate);
			for (var i = 0; i < 10; i++)
				PumpDispatcher();
			Assert.Same(template, tab.HeaderTemplate);
			Assert.Equal(loads, Volatile.Read(ref opened));
		}, icon: _ => ImageSource.FromStream(() =>
		{
			Interlocked.Increment(ref opened);
			return new MemoryStream(png);
		}));
	}

	// #991 review: a failed (or cancelled) load is not remembered, so the next refresh retries.
	[Fact]
	public void Tabs_StreamIcon_FailedLoadRetried()
	{
		var png = CreatePng();
		var opened = 0;
		RunShell((shell, handler, tabs) =>
		{
			var tab = tabs.Items.Cast<WTabItem>().First();
			var deadline = DateTime.UtcNow.AddSeconds(5);
			while (Volatile.Read(ref opened) == 0 && DateTime.UtcNow < deadline)
				PumpDispatcher();
			WaitForRequestCleared(tab);
			Assert.Null(tab.HeaderTemplate);

			shell.CurrentItem.CurrentItem = shell.CurrentItem.Items[1];
			handler.UpdateValue(nameof(Shell.CurrentItem));
			WaitForIcon(tab);
			Assert.Equal(4, LoadedIcon(tab).PixelWidth);
		}, icon: index => index == 0
			? ImageSource.FromStream(() => Interlocked.Increment(ref opened) == 1 ? throw new IOException("offline") : new MemoryStream(png))
			: new FontImageSource { Glyph = "\u2665", FontFamily = "Segoe UI Symbol", Size = 16 });
	}

	// #991 review: the same StreamImageSource pointed at other content loads that content on the
	// next tab refresh (MAUI raises no change for a source's content, so this is not live).
	[Fact]
	public void Tabs_StreamIcon_ReloadsChangedContentOnNextRefresh()
	{
		var small = CreatePng(4);
		var large = CreatePng(8);
		RunShell((shell, handler, tabs) =>
		{
			var tab = tabs.Items.Cast<WTabItem>().First();
			WaitForIcon(tab);
			Assert.Equal(4, LoadedIcon(tab).PixelWidth);

			((StreamImageSource)((ShellSection)tab.Tag).Icon).Stream = _ => Task.FromResult<Stream>(new MemoryStream(large));
			shell.CurrentItem.CurrentItem = shell.CurrentItem.Items[1];
			handler.UpdateValue(nameof(Shell.CurrentItem));
			var deadline = DateTime.UtcNow.AddSeconds(5);
			while ((tab.HeaderTemplate == null || LoadedIcon(tab).PixelWidth != 8) && DateTime.UtcNow < deadline)
				PumpDispatcher();
			Assert.Equal(8, LoadedIcon(tab).PixelWidth);
		}, icon: index => index == 0
			? ImageSource.FromStream(() => new MemoryStream(small))
			: new FontImageSource { Glyph = "\u2665", FontFamily = "Segoe UI Symbol", Size = 16 });
	}

	// #991 review: content the source is pointed at while a load is running is not shown under
	// the old content's key; the next refresh loads the new content.
	[Fact]
	public void Tabs_StreamIcon_ContentChangedDuringLoad_NotPublished()
	{
		var small = CreatePng(4);
		var large = CreatePng(8);
		var opened = 0;
		using var gate = new ManualResetEventSlim();
		var source = new StreamImageSource
		{
			Stream = _ => Task.Run<Stream>(() =>
			{
				Interlocked.Increment(ref opened);
				gate.Wait(TimeSpan.FromSeconds(10));
				return new MemoryStream(small);
			}),
		};
		RunShell((shell, handler, tabs) =>
		{
			try
			{
				var tab = tabs.Items.Cast<WTabItem>().First();
				var deadline = DateTime.UtcNow.AddSeconds(5);
				while (Volatile.Read(ref opened) == 0 && DateTime.UtcNow < deadline)
					PumpDispatcher();
				source.Stream = _ => Task.FromResult<Stream>(new MemoryStream(large));
				gate.Set();
				WaitForRequestCleared(tab);
				Assert.Null(tab.HeaderTemplate);

				shell.CurrentItem.CurrentItem = shell.CurrentItem.Items[1];
				handler.UpdateValue(nameof(Shell.CurrentItem));
				WaitForIcon(tab);
				Assert.Equal(8, LoadedIcon(tab).PixelWidth);
			}
			finally
			{
				gate.Set();
			}
		}, icon: index => index == 0 ? source : new FontImageSource { Glyph = "\u2665", FontFamily = "Segoe UI Symbol", Size = 16 });
	}

	// #991 review: a source that answers synchronously must not have its stream copied on the UI thread.
	[Fact]
	public void Tabs_SynchronousStreamIcon_CopiedOffUiThread()
	{
		var png = CreatePng();
		var stream = new ThreadRecordingStream(png);
		RunShell((shell, handler, tabs) =>
		{
			var tab = tabs.Items.Cast<WTabItem>().First();
			WaitForIcon(tab);
			Assert.NotEmpty(stream.ReadThreads);
			Assert.DoesNotContain(Environment.CurrentManagedThreadId, stream.ReadThreads);
		}, icon: index => index == 0
			? new StreamImageSource { Stream = _ => Task.FromResult<Stream>(stream) }
			: new FontImageSource { Glyph = "\u2665", FontFamily = "Segoe UI Symbol", Size = 16 });
	}

	sealed class ThreadRecordingStream : MemoryStream
	{
		public ThreadRecordingStream(byte[] bytes) : base(bytes, writable: false) { }
		public System.Collections.Concurrent.ConcurrentBag<int> ReadThreads { get; } = new();
		public override int Read(byte[] buffer, int offset, int count)
		{
			ReadThreads.Add(Environment.CurrentManagedThreadId);
			return base.Read(buffer, offset, count);
		}
		public override int Read(Span<byte> buffer)
		{
			ReadThreads.Add(Environment.CurrentManagedThreadId);
			return base.Read(buffer);
		}
		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			ReadThreads.Add(Environment.CurrentManagedThreadId);
			return base.ReadAsync(buffer, cancellationToken);
		}
		public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
		{
			ReadThreads.Add(Environment.CurrentManagedThreadId);
			return base.ReadAsync(buffer, offset, count, cancellationToken);
		}
	}

	// #991 review: a source that never answers (and ignores cancellation) must not block its
	// icon for good; the load gives up and the next refresh tries again.
	[Fact]
	public void Tabs_StreamIcon_StalledLoadTimesOut()
	{
		var png = CreatePng();
		var opened = 0;
		var timeout = typeof(ShellContainerView).GetProperty("TabIconLoadTimeout",
			System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
		var previous = timeout?.GetValue(null);
		timeout?.SetValue(null, TimeSpan.FromMilliseconds(300));
		try
		{
			RunShell((shell, handler, tabs) =>
			{
				var tab = tabs.Items.Cast<WTabItem>().First();
				var deadline = DateTime.UtcNow.AddSeconds(5);
				while (Volatile.Read(ref opened) == 0 && DateTime.UtcNow < deadline)
					PumpDispatcher();
				WaitForRequestCleared(tab);

				shell.CurrentItem.CurrentItem = shell.CurrentItem.Items[1];
				handler.UpdateValue(nameof(Shell.CurrentItem));
				WaitForIcon(tab);
				Assert.Equal(4, LoadedIcon(tab).PixelWidth);
			}, icon: index => index == 0
				? new StreamImageSource
				{
					Stream = _ => Interlocked.Increment(ref opened) == 1
						? new TaskCompletionSource<Stream>().Task
						: Task.FromResult<Stream>(new MemoryStream(png)),
				}
				: new FontImageSource { Glyph = "\u2665", FontFamily = "Segoe UI Symbol", Size = 16 });
		}
		finally
		{
			timeout?.SetValue(null, previous);
		}
	}

	// #991 review: when the deadline passes before the copy worker starts, the stream the
	// source already returned is still disposed.
	[Fact]
	public void Tabs_StreamIcon_TimeoutBeforeWorkerStarts_DisposesStream()
	{
		var streams = new System.Collections.Concurrent.ConcurrentQueue<DisposeTrackingStream>();
		var timeout = typeof(ShellContainerView).GetProperty("TabIconLoadTimeout",
			System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
		var previous = timeout?.GetValue(null);
		timeout?.SetValue(null, TimeSpan.Zero);
		try
		{
			RunShell((shell, handler, tabs) =>
			{
				var tab = tabs.Items.Cast<WTabItem>().First();
				WaitForRequestCleared(tab);

				// Hold every pool thread so the copy worker can only start after the deadline
				// has passed and the load has returned.
				ThreadPool.GetMinThreads(out var workers, out _);
				var busy = Enumerable.Range(0, workers * 2)
					.Select(_ => Task.Factory.StartNew(() => Thread.Sleep(500), CancellationToken.None,
						TaskCreationOptions.None, TaskScheduler.Default))
					.ToArray();
				shell.CurrentItem.CurrentItem = shell.CurrentItem.Items[1];
				handler.UpdateValue(nameof(Shell.CurrentItem));
				shell.CurrentItem.CurrentItem = shell.CurrentItem.Items[0];
				handler.UpdateValue(nameof(Shell.CurrentItem));

				var deadline = DateTime.UtcNow.AddSeconds(5);
				while ((streams.Count < 2 || streams.Any(s => !s.Disposed)) && DateTime.UtcNow < deadline)
					PumpDispatcher();
				Task.WaitAll(busy);
				Assert.True(streams.Count >= 2);
				Assert.All(streams, s => Assert.True(s.Disposed));
			}, icon: index => index == 0
				? new StreamImageSource
				{
					Stream = _ =>
					{
						var stream = new DisposeTrackingStream(CreatePng());
						streams.Enqueue(stream);
						return Task.FromResult<Stream>(stream);
					},
				}
				: new FontImageSource { Glyph = "\u2665", FontFamily = "Segoe UI Symbol", Size = 16 });
		}
		finally
		{
			timeout?.SetValue(null, previous);
		}
	}

	sealed class DisposeTrackingStream(byte[] data) : MemoryStream(data)
	{
		public volatile bool Disposed;

		protected override void Dispose(bool disposing)
		{
			Disposed = true;
			base.Dispose(disposing);
		}
	}

	// #991 review: a large, very thin image is reduced on both axes, never to zero pixels.
	[Fact]
	public void Tabs_ThinStreamIcon_DecodedAtTabSize()
	{
		var png = CreatePng(128, 2);
		RunShell((shell, handler, tabs) =>
		{
			var tab = tabs.Items.Cast<WTabItem>().First();
			WaitForIcon(tab);
			var icon = LoadedIcon(tab);
			Assert.Equal(32, icon.PixelWidth);
			Assert.Equal(1, icon.PixelHeight);
		}, icon: _ => ImageSource.FromStream(() => new MemoryStream(png)));
	}

	// #991 review: MAUI cancels an earlier load of a stream source when another starts, so
	// Shells (or a reconnected handler) sharing a source share one in-flight read.
	[Fact]
	public void Tabs_StreamIcon_SharedAcrossShells_ReadOnce()
	{
		var png = CreatePng();
		var opened = 0;
		using var gate = new ManualResetEventSlim();
		var shared = ImageSource.FromStream(() =>
		{
			Interlocked.Increment(ref opened);
			gate.Wait(TimeSpan.FromSeconds(10));
			return new MemoryStream(png);
		});
		StaHelper.RunOnSta(() =>
		{
			_ = System.Windows.Threading.Dispatcher.CurrentDispatcher;
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var handlers = new List<ShellHandler>();
			try
			{
				WTabItem Connect()
				{
					var shell = new Shell { Items = { new TabBar { Items = { Section("One", "\u2605", shared), Section("Two", "\u2665") } } } };
					var handler = new ShellHandler();
					handler.SetMauiContext(new WPFMauiContext(app.Services));
					handlers.Add(handler);
					handler.SetVirtualView(shell);
					handler.UpdateValue(nameof(Shell.CurrentItem));
					return MainGrid(handler).Children.OfType<WTabControl>().Single().Items.Cast<WTabItem>().First();
				}

				var first = Connect();
				var deadline = DateTime.UtcNow.AddSeconds(5);
				while (Volatile.Read(ref opened) == 0 && DateTime.UtcNow < deadline)
					PumpDispatcher();
				var second = Connect();
				for (var i = 0; i < 20; i++)
					PumpDispatcher();
				Assert.Equal(1, Volatile.Read(ref opened));

				gate.Set();
				WaitForIcon(first);
				WaitForIcon(second);
				Assert.Equal(4, LoadedIcon(second).PixelWidth);
				Assert.Equal(1, Volatile.Read(ref opened));
			}
			finally
			{
				gate.Set();
				foreach (var handler in handlers)
					((IElementHandler)handler).DisconnectHandler();
			}
		});
	}

	// #991 review: a font icon without its own colour follows the tab text colour in every
	// state (a WPF choice; WinUI's Shell renders it white), instead of a fixed pre-rendered colour.
	[Fact]
	public void Tabs_ColourlessFontIcon_FollowsTabState()
	{
		RunShell((shell, handler, tabs) =>
		{
			var items = tabs.Items.Cast<WTabItem>().ToArray();
			void LayOut()
			{
				handler.PlatformView.Measure(new System.Windows.Size(800, 600));
				handler.PlatformView.Arrange(new System.Windows.Rect(0, 0, 800, 600));
				handler.PlatformView.UpdateLayout();
			}
			System.Windows.Shapes.Rectangle Glyph(WTabItem tab)
			{
				LayOut();
				return Descendants(tab).OfType<System.Windows.Shapes.Rectangle>().Single(r => r.OpacityMask is System.Windows.Media.ImageBrush);
			}
			Color Fill(WTabItem tab)
			{
				var glyph = Glyph(tab);
				// Tinted live from the tab's text colour, not pre-rendered in a fixed colour.
				Assert.NotNull(System.Windows.Data.BindingOperations.GetBindingExpression(glyph, System.Windows.Shapes.Shape.FillProperty));
				return ((SolidColorBrush)glyph.Fill).Color;
			}

			Assert.Equal(Colors.Blue, Fill(items[0]));
			Assert.Equal(Colors.Gray, Fill(items[1]));

			shell.CurrentItem.CurrentItem = shell.CurrentItem.Items[1];
			handler.UpdateValue(nameof(Shell.CurrentItem));
			Assert.Equal(Colors.Gray, Fill(items[0]));
			Assert.Equal(Colors.Blue, Fill(items[1]));

			Shell.SetTabBarDisabledColor(shell, MauiColors.Orange);
			((ShellSection)items[0].Tag).IsEnabled = false;
			Assert.Equal(Colors.Orange, Fill(items[0]));
		}, colours: true, icon: index => new FontImageSource { Glyph = index == 0 ? "\u2605" : "\u2665", FontFamily = "Segoe UI Symbol", Size = 16 });
	}

	// #991 review: changing ShellSection.Icon at runtime must refresh the tab without a re-map.
	[Fact]
	public void Tabs_SectionIconChange_UpdatesTab()
	{
		RunShell((shell, handler, tabs) =>
		{
			var tab = tabs.Items.Cast<WTabItem>().First();
			var section = (ShellSection)tab.Tag;
			var before = LoadedIcon(tab);

			section.Icon = new FontImageSource { Glyph = "\u25A0", FontFamily = "Segoe UI Symbol", Color = MauiColors.Black, Size = 32 };
			PumpDispatcher();

			Assert.NotSame(before, LoadedIcon(tab));
			Assert.True(LoadedIcon(tab).PixelWidth > before.PixelWidth);

			section.Icon = null;
			PumpDispatcher();
			Assert.Null(tab.HeaderTemplate);
		});
	}

	// A section added later whose icon changes while its first icon starts loading (the
	// source's own code runs synchronously on the UI thread) still shows the new icon.
	[Fact]
	public void Tabs_SectionIconChange_DuringFirstLoad_UpdatesTab()
	{
		var png = CreatePng();
		RunShell((shell, handler, tabs) =>
		{
			PumpDispatcher();
			var added = Section("Three", "\u2666");
			added.Icon = new StreamImageSource
			{
				Stream = _ =>
				{
					added.Icon = new FontImageSource { Glyph = "\u25A0", FontFamily = "Segoe UI Symbol", Color = MauiColors.Black, Size = 32 };
					return Task.FromResult<Stream>(new MemoryStream(png));
				},
			};
			shell.Items[0].Items.Add(added);
			PumpDispatcher();
			var tab = tabs.Items.Cast<WTabItem>().Single(tab => ReferenceEquals(tab.Tag, added));
			WaitForIcon(tab);
			Assert.IsType<FontImageSource>(added.Icon);
			Assert.True(LoadedIcon(tab).PixelWidth > 4);
		});
	}
	// Once the handler disconnects, the section is no longer observed.
	[Fact]
	public void Tabs_SectionIconChange_AfterDisconnect_Ignored()
	{
		ShellSection? section = null;
		WTabItem? tab = null;
		System.Windows.DataTemplate? template = null;
		RunShell((shell, handler, tabs) =>
		{
			tab = tabs.Items.Cast<WTabItem>().First();
			section = (ShellSection)tab.Tag;
		}, after: () =>
		{
			// The subscription itself is gone (a leak would keep the view alive via the section).
			// BindableObject's handler storage is private and differs across MAUI versions, so this
			// check is skipped when neither known shape is present; the behaviour check below stays.
			const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
			var handlers = typeof(BindableObject).GetField(nameof(BindableObject.PropertyChanged), Flags)?.GetValue(section) is Delegate field
				? field.GetInvocationList()
				: typeof(BindableObject).GetMethod("GetPropertyChangedInvocationList", Flags, Type.EmptyTypes)?.Invoke(section, null) as IEnumerable<Delegate>;
			if (handlers is not null)
				Assert.DoesNotContain(handlers, static h => h.Method.Name == "OnSectionIconChanged");

			template = tab!.HeaderTemplate;
			section!.Icon = new FontImageSource { Glyph = "\u25A0", FontFamily = "Segoe UI Symbol", Color = MauiColors.Black, Size = 32 };
			PumpDispatcher();
			Assert.Same(template, tab.HeaderTemplate);
		});
	}

	static void WaitForIcon(WTabItem tab)
	{
		var deadline = DateTime.UtcNow.AddSeconds(5);
		while (tab.HeaderTemplate == null && DateTime.UtcNow < deadline)
			PumpDispatcher();
		Assert.NotNull(tab.HeaderTemplate);
	}

	static System.Windows.Media.Imaging.BitmapSource LoadedIcon(WTabItem tab)
	{
		var header = (System.Windows.Controls.Panel)tab.HeaderTemplate.LoadContent();
		var image = Assert.IsType<WImage>(header.Children[0]);
		return Assert.IsAssignableFrom<System.Windows.Media.Imaging.BitmapSource>(image.Source);
	}

	sealed class ForwardOnlyStream : Stream
	{
		readonly MemoryStream _inner;
		public ForwardOnlyStream(byte[] bytes) => _inner = new MemoryStream(bytes);
		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, Math.Min(count, 3));
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}

	static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject root)
	{
		for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
			yield return child;
			foreach (var descendant in Descendants(child))
				yield return descendant;
		}
	}

	static void PumpDispatcher()
	{
		var frame = new System.Windows.Threading.DispatcherFrame();
		System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
			System.Windows.Threading.DispatcherPriority.Background, new Action(() => frame.Continue = false));
		System.Windows.Threading.Dispatcher.PushFrame(frame);
		Thread.Sleep(10);
	}

	// Waits until the tab no longer has an icon load pending (it failed or was dropped).
	static void WaitForRequestCleared(WTabItem tab)
	{
		var property = (System.Windows.DependencyProperty)typeof(ShellContainerView)
			.GetField("TabIconRequestProperty", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
			.GetValue(null)!;
		var deadline = DateTime.UtcNow.AddSeconds(5);
		while (tab.ReadLocalValue(property) != System.Windows.DependencyProperty.UnsetValue && DateTime.UtcNow < deadline)
			PumpDispatcher();
		Assert.Equal(System.Windows.DependencyProperty.UnsetValue, tab.ReadLocalValue(property));
	}

	static byte[] CreatePng(int size = 4) => CreatePng(size, size);

	static byte[] CreatePng(int width, int height)
	{
		var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[width * height * 4], width * 4);
		var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
		encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
		using var stream = new MemoryStream();
		encoder.Save(stream);
		return stream.ToArray();
	}

	static void RunShell(Action<Shell, ShellHandler, WTabControl> test, bool colours = false, bool disableSecond = false, Func<int, ImageSource>? icon = null, Action? after = null)
	{
		StaHelper.RunOnSta(() =>
		{
			_ = System.Windows.Threading.Dispatcher.CurrentDispatcher;
			DispatcherProvider.SetCurrent(new WPFDispatcherProvider());
			using var app = MauiApp.CreateBuilder().UseMauiAppWPF<Application>().Build();
			var shell = new Shell
			{
				Items =
				{
					new TabBar
					{
						Items =
						{
							Section("One", "\u2605", icon?.Invoke(0)),
							Section("Two", "\u2665", icon?.Invoke(1)),
						},
					},
				},
			};
			if (colours)
			{
				Shell.SetTabBarBackgroundColor(shell, MauiColors.Red);
				Shell.SetTabBarTitleColor(shell, MauiColors.Blue);
				Shell.SetTabBarUnselectedColor(shell, MauiColors.Gray);
			}
			if (disableSecond)
			{
				((ShellSection)shell.Items[0].Items[1]).IsEnabled = false;
				Shell.SetTabBarDisabledColor(shell, MauiColors.Orange);
			}
			var handler = new ShellHandler();
			handler.SetMauiContext(new WPFMauiContext(app.Services));
			try
			{
				handler.SetVirtualView(shell);
				handler.UpdateValue(nameof(Shell.CurrentItem));
				var tabs = MainGrid(handler).Children.OfType<WTabControl>().Single();
				Assert.Equal(2, tabs.Items.Count);
				test(shell, handler, tabs);
			}
			finally
			{
				((IElementHandler)handler).DisconnectHandler();
			}
			after?.Invoke();
		});
	}

	static Tab Section(string title, string glyph, ImageSource? icon = null) => new()
	{
		Title = title,
		Icon = icon ?? new FontImageSource { Glyph = glyph, FontFamily = "Segoe UI Symbol", Color = MauiColors.Black, Size = 16 },
		Items = { new ShellContent { Content = new ContentPage { Title = title } } },
	};

	static WGrid MainGrid(ShellHandler handler) => (WGrid)handler.PlatformView.Children[1];

	static WBorder TabBarBackground(ShellHandler handler) =>
		MainGrid(handler).Children.OfType<WBorder>().Single(border => WGrid.GetRow(border) == 1);
}
