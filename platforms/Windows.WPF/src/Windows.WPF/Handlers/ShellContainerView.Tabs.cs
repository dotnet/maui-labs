#nullable enable
using System.Windows;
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
			foreach (var tab in _tabControl.Items.OfType<WTabItem>())
			{
				if (tab.Tag is ShellSection section)
					UpdateTabIcon(tab, section);
			}
		}

		void UpdateTabIcon(WTabItem tab, ShellSection section)
		{
			var icon = RenderTabIcon(section.Icon);
			tab.HeaderTemplate = icon == null ? null : CreateIconHeaderTemplate(icon);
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

		static WDataTemplate CreateIconHeaderTemplate(WImageSource icon)
		{
			var panel = new FrameworkElementFactory(typeof(WStackPanel));
			panel.SetValue(WStackPanel.OrientationProperty, WOrientation.Horizontal);

			var image = new FrameworkElementFactory(typeof(WImage));
			image.SetValue(WImage.SourceProperty, icon);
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
