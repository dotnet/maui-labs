#nullable enable
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Controls;
using MauiColor = Microsoft.Maui.Graphics.Color;
using WBorder = global::System.Windows.Controls.Border;
using WBrush = global::System.Windows.Media.Brush;
using WColor = global::System.Windows.Media.Color;
using WContentPresenter = global::System.Windows.Controls.ContentPresenter;
using WControlTemplate = global::System.Windows.Controls.ControlTemplate;
using WDataTemplate = global::System.Windows.DataTemplate;
using WImage = global::System.Windows.Controls.Image;
using WImageSource = global::System.Windows.Media.ImageSource;
using WOrientation = global::System.Windows.Controls.Orientation;
using WRectangle = global::System.Windows.Shapes.Rectangle;
using WSolidColorBrush = global::System.Windows.Media.SolidColorBrush;
using WStackPanel = global::System.Windows.Controls.StackPanel;
using WTabItem = global::System.Windows.Controls.TabItem;
using WThickness = global::System.Windows.Thickness;
using WVerticalAlignment = global::System.Windows.VerticalAlignment;

namespace Microsoft.Maui.Handlers.WPF
{
	// Shell tab bar icons and TabBar* appearance colours (#961 D27).
	public partial class ShellContainerView
	{
		const double TabIconSize = 16;

		static readonly WControlTemplate FlatTabTemplate = CreateFlatTabTemplate();

		WBorder? _tabBarBackground;
		WBrush? _tabSelectedBrush;
		WBrush? _tabUnselectedBrush;
		WBrush? _tabDisabledBrush;

		void AddTabBarBackground(global::System.Windows.Controls.Grid mainGrid)
		{
			// The default TabControl template leaves the tab strip transparent, so the bar
			// colour is painted by a border sharing the tab row.
			_tabBarBackground = new WBorder { Visibility = global::System.Windows.Visibility.Collapsed };
			SetRow(_tabBarBackground, 1);
			mainGrid.Children.Add(_tabBarBackground);
		}

		void UpdateTabIcons()
		{
			var tabs = _tabControl.Items.OfType<WTabItem>()
				.Where(static tab => tab.Tag is ShellSection)
				.ToArray();
			// Observe first, so an icon changed while the current one starts loading is seen.
			ObserveTabIcons(tabs.Select(static tab => (ShellSection)tab.Tag).ToHashSet());
			foreach (var tab in tabs)
			{
				if (tab.Tag is ShellSection section)
					UpdateTabIcon(tab, section);
			}
		}

		// A section's icon can change without the tabs being re-mapped (#991 review).
		readonly HashSet<ShellSection> _iconSections = new();

		void ObserveTabIcons(HashSet<ShellSection> sections)
		{
			foreach (var removed in _iconSections.Except(sections).ToArray())
				removed.PropertyChanged -= OnSectionIconChanged;
			foreach (var added in sections.Except(_iconSections).ToArray())
				added.PropertyChanged += OnSectionIconChanged;
			_iconSections.Clear();
			_iconSections.UnionWith(sections);
		}

		void OnSectionIconChanged(object? sender, global::System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (sender is not ShellSection section || e.PropertyName != nameof(ShellSection.Icon))
				return;

			void Update()
			{
				if (!_iconSections.Contains(section))
					return;
				var tab = _tabControl.Items.OfType<WTabItem>().FirstOrDefault(tab => ReferenceEquals(tab.Tag, section));
				if (tab != null)
					UpdateTabIcon(tab, section);
			}

			if (Dispatcher.CheckAccess())
				Update();
			else
				Dispatcher.InvokeAsync(Update);
		}

		void UpdateTabIcon(WTabItem tab, ShellSection section)
		{
			var source = section.Icon;
			if (source == null || MauiContext == null)
			{
				SetTabIconRequest(tab, null);
				tab.HeaderTemplate = null;
				return;
			}
			// Stream and URI icons load off the UI thread. A tab refresh (every navigation
			// re-maps the tabs) with the same source keeps the icon or the load in flight, and
			// a new source keeps the old icon until its replacement is ready.
			if (source is IStreamImageSource or IUriImageSource)
			{
				var key = TabIconKey(source);
				if (GetTabIconRequest(tab) is { } current && Equals(current.Key, key))
					return;
				var request = new TabIconRequest(source, key);
				SetTabIconRequest(tab, request);
				_ = LoadTabIconAsync(tab, section, request);
				return;
			}
			SetTabIconRequest(tab, null);
			var icon = RenderTabIcon(source);
			tab.HeaderTemplate = icon == null ? null : CreateIconHeaderTemplate(icon, TintsWithTab(source));
		}

		// WPF policy: a font icon without its own colour follows the tab text colour (selected,
		// unselected and disabled); coloured font icons and bitmaps keep their colours. (WinUI's
		// Shell renders colourless font icons white and bitmaps monochrome, and drops stream icons.)
		static bool TintsWithTab(ImageSource source) => source is IFontImageSource { Color: null };

		// A source instance can be pointed at other content, which must load again.
		static object TabIconKey(ImageSource source) => source switch
		{
			UriImageSource uri => (source, uri.Uri),
			StreamImageSource stream => (source, (object?)stream.Stream),
			_ => source,
		};

		sealed class TabIconRequest
		{
			public TabIconRequest(ImageSource source, object key)
			{
				Source = source;
				Key = key;
			}
			public ImageSource Source { get; }
			public object Key { get; }
		}

		static readonly DependencyProperty TabIconRequestProperty = DependencyProperty.RegisterAttached(
			"TabIconRequest", typeof(TabIconRequest), typeof(ShellContainerView));

		static TabIconRequest? GetTabIconRequest(WTabItem tab) => (TabIconRequest?)tab.GetValue(TabIconRequestProperty);

		static void SetTabIconRequest(WTabItem tab, TabIconRequest? request)
		{
			if (request == null)
				tab.ClearValue(TabIconRequestProperty);
			else
				tab.SetValue(TabIconRequestProperty, request);
		}

		// One load per source content at a time, shared by every Shell. Only loads in flight are
		// shared: a finished load (including a failed one) is never joined, so a refresh after a
		// failure tries again.
		static readonly object s_tabIconLoadsLock = new();
		static readonly Dictionary<object, Task<WImageSource?>> s_tabIconLoads = new();

		// A source that never answers can't block its icon (or keep tabs alive) for longer than this.
		internal static TimeSpan TabIconLoadTimeout { get; set; } = TimeSpan.FromSeconds(30);
		const int MaxTabIconBytes = 16 * 1024 * 1024;

		// Pending loads never publish to this container's tabs once the handler is disconnected.
		internal void CancelTabIconLoads()
		{
			ObserveTabIcons(new HashSet<ShellSection>());
			foreach (var tab in _tabControl.Items.OfType<WTabItem>())
				SetTabIconRequest(tab, null);
		}

		async Task LoadTabIconAsync(WTabItem tab, ShellSection section, TabIconRequest request)
		{
			var logger = MauiContext?.Services.GetService<ILogger<ShellContainerView>>();
			try
			{
				Task<WImageSource?>? load;
				Task<Task<WImageSource?>>? start = null;
				lock (s_tabIconLoadsLock)
				{
					if (!s_tabIconLoads.TryGetValue(request.Key, out load) || load.IsCompleted)
					{
						var key = request.Key;
						var read = CreateIconRead(request.Source);
						start = new Task<Task<WImageSource?>>(() => LoadIconAsync(read, request.Source, logger));
						load = start.Unwrap();
						s_tabIconLoads[key] = load;
						_ = load.ContinueWith(completed =>
						{
							lock (s_tabIconLoadsLock)
							{
								if (s_tabIconLoads.TryGetValue(key, out var current) && current == completed)
									s_tabIconLoads.Remove(key);
							}
						}, TaskScheduler.Default);
					}
				}
				// The source's own code starts on the UI thread, outside the lock.
				start?.RunSynchronously();
				var icon = await load.ConfigureAwait(false);
				await tab.Dispatcher.InvokeAsync(() => ApplyTabIcon(tab, section, request, icon));
			}
			catch (OperationCanceledException)
			{
				// The dispatcher shut down before the icon arrived.
			}
			catch (Exception ex)
			{
				logger?.LogWarning(ex, "Failed to show the Shell tab icon {Source}.", request.Source);
			}
		}

		void ApplyTabIcon(WTabItem tab, ShellSection section, TabIconRequest request, WImageSource? icon)
		{
			// Only the tab's latest request may publish: the section may have been given
			// another icon (or its source pointed at other content), the tab rebuilt or
			// removed, or the handler disconnected meanwhile.
			if (!ReferenceEquals(GetTabIconRequest(tab), request) || !ReferenceEquals(tab.Tag, section)
				|| !_tabControl.Items.Contains(tab))
				return;
			if (!ReferenceEquals(section.Icon, request.Source) || !Equals(TabIconKey(request.Source), request.Key))
				icon = null;
			if (icon == null)
			{
				// Not remembered as loaded, so the next tab refresh tries again.
				SetTabIconRequest(tab, null);
				tab.HeaderTemplate = null;
				return;
			}
			tab.HeaderTemplate = CreateIconHeaderTemplate(icon, tint: false);
		}

		// Captures what the source points at now, on the UI thread, so the read can't pick up
		// content the source is pointed at later. Reading a private copy (or the stream delegate
		// directly) also keeps the tab from cancelling the source's other loads.
		static Func<CancellationToken, Task<Stream?>>? CreateIconRead(ImageSource source)
		{
			switch (source)
			{
				case IUriImageSource { Uri: { IsFile: true } fileUri }:
					var path = fileUri.LocalPath;
					// Read through the capped copy, so a huge file is rejected instead of loaded whole.
					return token => Task.Run<Stream?>(() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true), token);
				case UriImageSource { Uri: { } uri } uriSource:
					IStreamImageSource copy = new UriImageSource
					{
						Uri = uri,
						CachingEnabled = uriSource.CachingEnabled,
						CacheValidity = uriSource.CacheValidity,
					};
					return async token => await copy.GetStreamAsync(token).ConfigureAwait(false);
				case StreamImageSource { Stream: { } stream }:
					return async token => await stream(token).ConfigureAwait(false);
				case IStreamImageSource other:
					return async token => await other.GetStreamAsync(token).ConfigureAwait(false);
				default:
					return null;
			}
		}

		static async Task<WImageSource?> LoadIconAsync(Func<CancellationToken, Task<Stream?>>? read, ImageSource source, ILogger? logger)
		{
			if (read == null)
				return null;
			using var timeout = new CancellationTokenSource(TabIconLoadTimeout);
			try
			{
				// The source's own code starts on the UI thread (as MAUI's image services call it);
				// the copy and decode always run on the thread pool, even when the source answers
				// synchronously. The deadline covers all of it, and WaitAsync also ends the load
				// when a source ignores the token.
				var token = timeout.Token;
				var stream = read(token);
				// The token is captured first: if the deadline passes before the worker starts,
				// the worker still takes the stream and disposes it.
				var pipeline = Task.Run(() => ReadAndDecodeAsync(stream, token), CancellationToken.None);
				// A pipeline abandoned by the deadline may still fail later; observe it.
				_ = pipeline.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
					TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
				return await pipeline.WaitAsync(token).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (timeout.IsCancellationRequested)
			{
				logger?.LogWarning("Timed out loading the Shell tab icon {Source}.", source);
				return null;
			}
			catch (OperationCanceledException)
			{
				return null;
			}
			catch (Exception ex)
			{
				logger?.LogWarning(ex, "Failed to load the Shell tab icon {Source}.", source);
				return null;
			}
		}

		// Reads the whole image into memory, so non-seekable streams decode like any other.
		static async Task<WImageSource?> ReadAndDecodeAsync(Task<Stream?> read, CancellationToken token)
		{
			using var stream = await read.ConfigureAwait(false);
			if (stream == null)
				return null;
			token.ThrowIfCancellationRequested();
			using var buffer = new MemoryStream();
			var chunk = new byte[81920];
			int count;
			while ((count = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) > 0)
			{
				if (buffer.Length + count > MaxTabIconBytes)
					throw new InvalidDataException($"The icon is larger than {MaxTabIconBytes} bytes.");
				buffer.Write(chunk, 0, count);
			}
			token.ThrowIfCancellationRequested();
			return DecodeTabIcon(buffer.ToArray());
		}

		// Decodes at the size the tab shows the icon (with room for 200% scaling) and returns a
		// frozen copy that doesn't keep the encoded bytes alive. Runs off the UI thread.
		internal static WImageSource DecodeTabIcon(byte[] bytes)
		{
			var target = (int)System.Math.Ceiling(TabIconSize * 2);
			var frame = global::System.Windows.Media.Imaging.BitmapDecoder.Create(new MemoryStream(bytes, writable: false),
				global::System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation,
				global::System.Windows.Media.Imaging.BitmapCacheOption.None).Frames[0];
			var bitmap = new global::System.Windows.Media.Imaging.BitmapImage();
			bitmap.BeginInit();
			bitmap.StreamSource = new MemoryStream(bytes, writable: false);
			bitmap.CacheOption = global::System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
			var scale = System.Math.Min(1.0, (double)target / System.Math.Max(frame.PixelWidth, frame.PixelHeight));
			if (scale < 1)
			{
				// Both axes are set so a very thin image can't round down to zero pixels.
				bitmap.DecodePixelWidth = System.Math.Max(1, (int)System.Math.Round(frame.PixelWidth * scale));
				bitmap.DecodePixelHeight = System.Math.Max(1, (int)System.Math.Round(frame.PixelHeight * scale));
			}
			bitmap.EndInit();
			var detached = new global::System.Windows.Media.Imaging.WriteableBitmap(bitmap);
			detached.Freeze();
			return detached;
		}
		WImageSource? RenderTabIcon(ImageSource? source)
		{
			if (source == null || MauiContext == null)
				return null;
			try
			{
				var image = new WImage();
				SetIconSource(image, source, MauiContext);
				return image.Source;
			}
			catch
			{
				return null;
			}
		}

		static WDataTemplate CreateIconHeaderTemplate(WImageSource icon, bool tint)
		{
			var panel = new FrameworkElementFactory(typeof(WStackPanel));
			panel.SetValue(WStackPanel.OrientationProperty, WOrientation.Horizontal);

			FrameworkElementFactory image;
			if (tint)
			{
				// The glyph is a mask over the tab's current text colour, so every tab state
				// (and theme) repaints it without re-rendering.
				var mask = new global::System.Windows.Media.ImageBrush(icon) { Stretch = global::System.Windows.Media.Stretch.Uniform };
				mask.Freeze();
				image = new FrameworkElementFactory(typeof(WRectangle));
				image.SetValue(UIElement.OpacityMaskProperty, mask);
				image.SetBinding(WRectangle.FillProperty, new System.Windows.Data.Binding
				{
					Path = new PropertyPath(global::System.Windows.Documents.TextElement.ForegroundProperty),
					RelativeSource = global::System.Windows.Data.RelativeSource.Self,
				});
			}
			else
			{
				image = new FrameworkElementFactory(typeof(WImage));
				image.SetValue(WImage.SourceProperty, icon);
			}
			image.SetValue(FrameworkElement.WidthProperty, TabIconSize);
			image.SetValue(FrameworkElement.HeightProperty, TabIconSize);
			image.SetValue(FrameworkElement.MarginProperty, new WThickness(0, 0, 6, 0));
			image.SetValue(FrameworkElement.VerticalAlignmentProperty, WVerticalAlignment.Center);
			panel.AppendChild(image);

			// A ContentPresenter keeps non-string headers (custom UIElements) working.
			var text = new FrameworkElementFactory(typeof(WContentPresenter));
			text.SetBinding(WContentPresenter.ContentProperty, new System.Windows.Data.Binding());
			text.SetValue(FrameworkElement.VerticalAlignmentProperty, WVerticalAlignment.Center);
			panel.AppendChild(text);

			var template = new WDataTemplate { VisualTree = panel };
			template.Seal();
			return template;
		}

		internal void UpdateTabBarAppearance(Shell shell)
		{
			// Effective colours as in ShellAppearance: each TabBar* colour falls back to
			// its general Shell counterpart.
			var background = ResolveTabBarColor(shell, Shell.TabBarBackgroundColorProperty) ?? ResolveTabBarColor(shell, Shell.BackgroundColorProperty);
			var foreground = ResolveTabBarColor(shell, Shell.TabBarForegroundColorProperty) ?? ResolveTabBarColor(shell, Shell.ForegroundColorProperty);
			var title = ResolveTabBarColor(shell, Shell.TabBarTitleColorProperty) ?? ResolveTabBarColor(shell, Shell.TitleColorProperty);
			var unselected = ResolveTabBarColor(shell, Shell.TabBarUnselectedColorProperty) ?? ResolveTabBarColor(shell, Shell.UnselectedColorProperty);
			var disabled = ResolveTabBarColor(shell, Shell.TabBarDisabledColorProperty) ?? ResolveTabBarColor(shell, Shell.DisabledColorProperty);
			var customized = background != null || foreground != null || title != null || unselected != null || disabled != null;

			if (_tabBarBackground != null)
			{
				_tabBarBackground.Background = ToBrush(background);
				_tabBarBackground.Visibility = _tabControl.Visibility;
			}

			_tabSelectedBrush = ToBrush(title ?? foreground);
			_tabUnselectedBrush = ToBrush(unselected);
			_tabDisabledBrush = ToBrush(disabled);
			foreach (var tab in _tabControl.Items.OfType<WTabItem>())
			{
				// The disabled colour is a per-tab foreground, so it follows the tab's own state.
				tab.IsEnabledChanged -= OnTabIsEnabledChanged;
				tab.IsEnabledChanged += OnTabIsEnabledChanged;
				// Clear (not null) so uncustomised tabs keep the theme's TabItem template.
				SetOrClear(tab, global::System.Windows.Controls.Control.TemplateProperty, customized ? FlatTabTemplate : null);
				// The bar behind the tabs already paints the background; a tab painting it again
				// would double a translucent colour. Transparent keeps the tab clickable.
				SetOrClear(tab, global::System.Windows.Controls.Control.BackgroundProperty,
					customized ? global::System.Windows.Media.Brushes.Transparent : null);
				UpdateTabForeground(tab);
			}
		}

		void OnTabIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
		{
			// Tabs removed by a rebuild keep the handler; only live tabs are repainted.
			if (sender is WTabItem tab && _tabControl.Items.Contains(tab))
				UpdateTabForeground(tab);
		}

		void UpdateTabForeground(WTabItem tab) =>
			SetOrClear(tab, global::System.Windows.Controls.Control.ForegroundProperty,
				!tab.IsEnabled && _tabDisabledBrush != null ? _tabDisabledBrush
				: tab.IsSelected ? _tabSelectedBrush : _tabUnselectedBrush);

		static MauiColor? ResolveTabBarColor(Shell shell, BindableProperty property)
		{
			// Same precedence as Shell appearance: the displayed page wins, then its
			// ShellContent, section, item and finally the Shell itself.
			BindableObject?[] candidates =
			{
				shell.CurrentPage,
				shell.CurrentItem?.CurrentItem?.CurrentItem,
				shell.CurrentItem?.CurrentItem,
				shell.CurrentItem,
				shell,
			};
			foreach (var candidate in candidates)
			{
				if (candidate != null && candidate.IsSet(property) && candidate.GetValue(property) is MauiColor color)
					return color;
			}
			return null;
		}

		static WBrush? ToBrush(MauiColor? color) => color == null
			? null
			: new WSolidColorBrush(WColor.FromArgb(
				(byte)(color.Alpha * 255), (byte)(color.Red * 255),
				(byte)(color.Green * 255), (byte)(color.Blue * 255)));

		static void SetOrClear(DependencyObject target, DependencyProperty property, object? value)
		{
			if (value == null)
				target.ClearValue(property);
			else
				target.SetValue(property, value);
		}

		static WControlTemplate CreateFlatTabTemplate()
		{
			// The default (Aero2) tab template hard-codes its own colours, so customised
			// tab bars use a flat tab that paints Background and underlines the selection.
			var border = new FrameworkElementFactory(typeof(WBorder), "Bd");
			border.SetValue(WBorder.BackgroundProperty, new global::System.Windows.TemplateBindingExtension(global::System.Windows.Controls.Control.BackgroundProperty));
			border.SetValue(WBorder.BorderBrushProperty, new global::System.Windows.TemplateBindingExtension(global::System.Windows.Controls.Control.ForegroundProperty));
			border.SetValue(WBorder.BorderThicknessProperty, new WThickness(0));
			border.SetValue(WBorder.PaddingProperty, new WThickness(12, 6, 12, 6));
			border.SetValue(UIElement.SnapsToDevicePixelsProperty, true);

			var content = new FrameworkElementFactory(typeof(WContentPresenter));
			content.SetValue(WContentPresenter.ContentSourceProperty, "Header");
			content.SetValue(FrameworkElement.VerticalAlignmentProperty, WVerticalAlignment.Center);
			content.SetValue(UIElement.FocusableProperty, false);
			border.AppendChild(content);

			var template = new WControlTemplate(typeof(WTabItem)) { VisualTree = border };
			var selected = new System.Windows.Trigger { Property = WTabItem.IsSelectedProperty, Value = true };
			selected.Setters.Add(new System.Windows.Setter(WBorder.BorderThicknessProperty, new WThickness(0, 0, 0, 2), "Bd"));
			template.Triggers.Add(selected);
			var disabled = new System.Windows.Trigger { Property = UIElement.IsEnabledProperty, Value = false };
			disabled.Setters.Add(new System.Windows.Setter(UIElement.OpacityProperty, 0.4, "Bd"));
			template.Triggers.Add(disabled);
			template.Seal();
			return template;
		}
	}
}
