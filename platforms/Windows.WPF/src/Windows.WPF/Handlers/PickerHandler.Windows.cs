using System.Windows;
using System.Windows.Media;
using Trigger = System.Windows.Trigger;
using Setter = System.Windows.Setter;
using Brush = System.Windows.Media.Brush;
using Colors = System.Windows.Media.Colors;
using VerticalAlignment = System.Windows.VerticalAlignment;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using TemplateBindingExtension = System.Windows.TemplateBindingExtension;
using RelativeSource = System.Windows.Data.RelativeSource;
using WColor = System.Windows.Media.Color;
using WSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WComboBox = System.Windows.Controls.ComboBox;
using WSelectionChangedEventArgs = System.Windows.Controls.SelectionChangedEventArgs;

namespace Microsoft.Maui.Handlers.WPF
{
	public partial class PickerHandler : WPFViewHandler<IPicker, WComboBox>
	{
		bool _updating;

		// WinUI shows Picker.Title as a header above a 32px box (59px in total) and keeps the
		// app's Background/TextColor. The Aero2 ComboBox template paints its own gradient and
		// has no header, so a navy picker rendered grey and a titled picker showed nothing.
		internal static readonly DependencyProperty HeaderProperty =
			DependencyProperty.RegisterAttached("Header", typeof(string), typeof(PickerHandler), new PropertyMetadata(null));

		internal static readonly DependencyProperty HeaderForegroundProperty =
			DependencyProperty.RegisterAttached("HeaderForeground", typeof(Brush), typeof(PickerHandler), new PropertyMetadata(SystemColors.ControlTextBrush));


		static readonly WSolidColorBrush PopupBorderBrush = CreateFrozenBrush(WColor.FromRgb(0xAC, 0xAC, 0xAC));

		// Field and drop-down follow the system colours unless the app sets its own.
		static void SetDefaultBackground(WComboBox comboBox) =>
			comboBox.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, SystemColors.WindowBrushKey);

		static WSolidColorBrush CreateFrozenBrush(WColor color)
		{
			var brush = new WSolidColorBrush(color);
			brush.Freeze();
			return brush;
		}

		protected override WComboBox CreatePlatformView()
		{
			var comboBox = new WComboBox
			{
				MinWidth = 100,
				Padding = new System.Windows.Thickness(12, 5, 32, 7),
				VerticalContentAlignment = VerticalAlignment.Center,
				Template = CreatePickerTemplate(),
			};
			SetDefaultBackground(comboBox);
			return comboBox;
		}

		internal static System.Windows.Controls.ControlTemplate CreatePickerTemplate()
		{
			var template = new System.Windows.Controls.ControlTemplate(typeof(WComboBox));
			var templatedParent = RelativeSource.TemplatedParent;

			var root = new FrameworkElementFactory(typeof(System.Windows.Controls.Grid), "Root");
			var headerRow = new FrameworkElementFactory(typeof(System.Windows.Controls.RowDefinition));
			headerRow.SetValue(System.Windows.Controls.RowDefinition.HeightProperty, System.Windows.GridLength.Auto);
			var boxRow = new FrameworkElementFactory(typeof(System.Windows.Controls.RowDefinition));
			boxRow.SetValue(System.Windows.Controls.RowDefinition.HeightProperty, new System.Windows.GridLength(1, System.Windows.GridUnitType.Star));
			root.AppendChild(headerRow);
			root.AppendChild(boxRow);

			var header = new FrameworkElementFactory(typeof(System.Windows.Controls.TextBlock), "Header");
			header.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new System.Windows.Data.Binding { Path = new PropertyPath("(0)", HeaderProperty), RelativeSource = templatedParent });
			header.SetBinding(System.Windows.Controls.TextBlock.ForegroundProperty, new System.Windows.Data.Binding { Path = new PropertyPath("(0)", HeaderForegroundProperty), RelativeSource = templatedParent });
			header.SetValue(FrameworkElement.MarginProperty, new System.Windows.Thickness(0, 0, 0, 8));
			header.SetValue(System.Windows.Controls.Grid.RowProperty, 0);
			root.AppendChild(header);

			var box = new FrameworkElementFactory(typeof(System.Windows.Controls.Grid), "Box");
			box.SetValue(System.Windows.Controls.Grid.RowProperty, 1);
			box.SetValue(FrameworkElement.MinHeightProperty, 32.0);

			var border = new FrameworkElementFactory(typeof(System.Windows.Controls.Border), "Bd");
			border.SetValue(System.Windows.Controls.Border.BackgroundProperty, new TemplateBindingExtension(System.Windows.Controls.Control.BackgroundProperty));
			border.SetValue(System.Windows.Controls.Border.BorderBrushProperty, new TemplateBindingExtension(System.Windows.Controls.Control.BorderBrushProperty));
			border.SetValue(System.Windows.Controls.Border.BorderThicknessProperty, new TemplateBindingExtension(System.Windows.Controls.Control.BorderThicknessProperty));
			border.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new System.Windows.CornerRadius(4));
			border.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
			box.AppendChild(border);

			var content = new FrameworkElementFactory(typeof(System.Windows.Controls.ContentPresenter), "ContentSite");
			content.SetValue(System.Windows.Controls.ContentPresenter.ContentProperty, new TemplateBindingExtension(WComboBox.SelectionBoxItemProperty));
			content.SetValue(System.Windows.Controls.ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(WComboBox.SelectionBoxItemTemplateProperty));
			content.SetValue(System.Windows.Controls.ContentPresenter.ContentStringFormatProperty, new TemplateBindingExtension(WComboBox.SelectionBoxItemStringFormatProperty));
			content.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(System.Windows.Controls.Control.PaddingProperty));
			content.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(System.Windows.Controls.Control.HorizontalContentAlignmentProperty));
			content.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(System.Windows.Controls.Control.VerticalContentAlignmentProperty));
			content.SetValue(UIElement.IsHitTestVisibleProperty, false);
			content.SetValue(System.Windows.Controls.ContentPresenter.RecognizesAccessKeyProperty, false);
			box.AppendChild(content);

			var chevron = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path), "Chevron");
			chevron.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 0,0 L 4,4 L 8,0"));
			chevron.SetValue(System.Windows.Shapes.Shape.StrokeProperty, new TemplateBindingExtension(System.Windows.Controls.Control.ForegroundProperty));
			chevron.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.0);
			chevron.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
			chevron.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
			chevron.SetValue(FrameworkElement.MarginProperty, new System.Windows.Thickness(0, 0, 12, 0));
			chevron.SetValue(UIElement.IsHitTestVisibleProperty, false);
			box.AppendChild(chevron);

			var toggleTemplate = new System.Windows.Controls.ControlTemplate(typeof(System.Windows.Controls.Primitives.ToggleButton));
			var hit = new FrameworkElementFactory(typeof(System.Windows.Controls.Border));
			hit.SetValue(System.Windows.Controls.Border.BackgroundProperty, Brushes.Transparent);
			toggleTemplate.VisualTree = hit;

			var toggle = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.ToggleButton), "Toggle");
			toggle.SetValue(System.Windows.Controls.Control.TemplateProperty, toggleTemplate);
			toggle.SetValue(UIElement.FocusableProperty, false);
			toggle.SetValue(System.Windows.Controls.Primitives.ButtonBase.ClickModeProperty, System.Windows.Controls.ClickMode.Press);
			toggle.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new System.Windows.Data.Binding
			{
				Path = new PropertyPath(WComboBox.IsDropDownOpenProperty),
				RelativeSource = templatedParent,
				Mode = System.Windows.Data.BindingMode.TwoWay,
			});
			box.AppendChild(toggle);

			var popup = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.Popup), "PART_Popup");
			popup.SetValue(System.Windows.Controls.Primitives.Popup.PlacementProperty, System.Windows.Controls.Primitives.PlacementMode.Bottom);
			popup.SetValue(UIElement.FocusableProperty, false);
			popup.SetValue(System.Windows.Controls.Primitives.Popup.PopupAnimationProperty, System.Windows.Controls.Primitives.PopupAnimation.None);
			popup.SetBinding(System.Windows.Controls.Primitives.Popup.IsOpenProperty, new System.Windows.Data.Binding
			{
				Path = new PropertyPath(WComboBox.IsDropDownOpenProperty),
				RelativeSource = templatedParent,
			});

			// The drop-down uses system colours like WinUI, not the picker's TextColor, so a
			// white-on-navy picker still lists readable items.
			var dropDown = new FrameworkElementFactory(typeof(System.Windows.Controls.Border), "DropDownBorder");
			dropDown.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, SystemColors.WindowBrushKey);
			dropDown.SetValue(System.Windows.Controls.Border.BorderBrushProperty, PopupBorderBrush);
			dropDown.SetValue(System.Windows.Controls.Border.BorderThicknessProperty, new System.Windows.Thickness(1));
			dropDown.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, SystemColors.WindowTextBrushKey);
			dropDown.SetBinding(FrameworkElement.MinWidthProperty, new System.Windows.Data.Binding { Path = new PropertyPath(FrameworkElement.ActualWidthProperty), RelativeSource = templatedParent });
			dropDown.SetBinding(FrameworkElement.MaxHeightProperty, new System.Windows.Data.Binding { Path = new PropertyPath(WComboBox.MaxDropDownHeightProperty), RelativeSource = templatedParent });

			var scroll = new FrameworkElementFactory(typeof(System.Windows.Controls.ScrollViewer));
			var items = new FrameworkElementFactory(typeof(System.Windows.Controls.ItemsPresenter));
			items.SetValue(System.Windows.Input.KeyboardNavigation.DirectionalNavigationProperty, System.Windows.Input.KeyboardNavigationMode.Contained);
			scroll.AppendChild(items);
			dropDown.AppendChild(scroll);
			popup.AppendChild(dropDown);
			box.AppendChild(popup);

			root.AppendChild(box);
			template.VisualTree = root;

			var noHeader = new Trigger { Property = HeaderProperty, Value = null };
			noHeader.Setters.Add(new Setter(UIElement.VisibilityProperty, System.Windows.Visibility.Collapsed, "Header"));
			template.Triggers.Add(noHeader);

			var emptyHeader = new Trigger { Property = HeaderProperty, Value = string.Empty };
			emptyHeader.Setters.Add(new Setter(UIElement.VisibilityProperty, System.Windows.Visibility.Collapsed, "Header"));
			template.Triggers.Add(emptyHeader);

			var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
			disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "Box"));
			template.Triggers.Add(disabled);

			return template;
		}

		protected override void ConnectHandler(WComboBox platformView)
		{
			base.ConnectHandler(platformView);
			platformView.SelectionChanged += OnSelectionChanged;
			Microsoft.Maui.Platforms.Windows.WPF.ThemeManager.ThemeChanged += OnThemeChanged;
		}

		// The untitled-colour fallback depends on the app theme.
		void OnThemeChanged(AppTheme theme)
		{
			// The typed VirtualView/PlatformView getters throw once disconnected, and the
			// queued update can run after that, so check through the nullable interface.
			var handler = (IElementHandler)this;
			if (handler.VirtualView is not IPicker view || handler.PlatformView is not WComboBox comboBox || view.TitleColor != null)
				return;
			comboBox.Dispatcher.InvokeAsync(() =>
			{
				if (ReferenceEquals(handler.VirtualView, view) && ReferenceEquals(handler.PlatformView, comboBox) && view.TitleColor == null)
					MapTitleColor(this, view);
			});
		}

		protected override void DisconnectHandler(WComboBox platformView)
		{
			platformView.SelectionChanged -= OnSelectionChanged;
			Microsoft.Maui.Platforms.Windows.WPF.ThemeManager.ThemeChanged -= OnThemeChanged;
			base.DisconnectHandler(platformView);
		}

		void OnSelectionChanged(object sender, WSelectionChangedEventArgs e)
		{
			if (VirtualView == null || _updating) return;
			_updating = true;
			try
			{
				VirtualView.SelectedIndex = PlatformView.SelectedIndex;
			}
			finally
			{
				_updating = false;
			}
		}

		static System.Windows.Media.SolidColorBrush? ToBrush(Microsoft.Maui.Graphics.Color? color)
		{
			if (color == null) return null;
			return new System.Windows.Media.SolidColorBrush(
				System.Windows.Media.Color.FromArgb(
					(byte)(color.Alpha * 255), (byte)(color.Red * 255),
					(byte)(color.Green * 255), (byte)(color.Blue * 255)));
		}

		public static void MapTitle(PickerHandler handler, IPicker picker)
		{
			handler.PlatformView.SetValue(HeaderProperty, picker.Title);
		}

		public static void MapTitleColor(PickerHandler handler, IPicker picker)
		{
			// The header sits on the page, not in the field, so without a TitleColor it uses
			// the same theme-aware text colour as Label.
			var brush = ToBrush(picker.TitleColor);
			if (brush == null)
			{
				bool dark = Microsoft.Maui.Controls.Application.Current?.RequestedTheme == AppTheme.Dark;
				brush = dark ? ToBrush(Microsoft.Maui.Graphics.Colors.White) : ToBrush(Microsoft.Maui.Graphics.Color.FromRgb(26, 26, 26));
			}
			handler.PlatformView.SetValue(HeaderForegroundProperty, brush);
		}

		public static void MapSelectedIndex(PickerHandler handler, IPicker picker)
		{
			if (handler._updating) return;
			handler._updating = true;
			try
			{
				if (handler.PlatformView.SelectedIndex != picker.SelectedIndex)
					handler.PlatformView.SelectedIndex = picker.SelectedIndex;
			}
			finally
			{
				handler._updating = false;
			}
		}

		public static void MapTextColor(PickerHandler handler, IPicker picker)
		{
			var brush = ToBrush(picker.TextColor);
			if (brush != null)
				handler.PlatformView.Foreground = brush;
			else
				handler.PlatformView.ClearValue(System.Windows.Controls.Control.ForegroundProperty);
		}

		public static void MapFont(PickerHandler handler, IPicker picker)
		{
			var font = picker.Font;

			if (font.Size > 0)
				handler.PlatformView.FontSize = font.Size;

			handler.PlatformView.FontWeight = font.Weight >= FontWeight.Bold
				? System.Windows.FontWeights.Bold
				: System.Windows.FontWeights.Normal;

			handler.PlatformView.FontStyle =
				(font.Slant == FontSlant.Italic || font.Slant == FontSlant.Oblique)
					? FontStyles.Italic
					: FontStyles.Normal;

			Microsoft.Maui.Platforms.Windows.WPF.WPFFontManager.ApplyFontFamily(handler.PlatformView, font, handler.MauiContext);
		}

		public static void MapCharacterSpacing(PickerHandler handler, IPicker picker)
		{
			// WPF ComboBox doesn't have a direct CharacterSpacing property.
		}

		public static void MapBackground(PickerHandler handler, IPicker picker)
		{
			var brush = Microsoft.Maui.Controls.Hosting.WPF.AppHostBuilderExtensions.ConvertPaintToBrush(picker.Background);
			if (brush != null)
				handler.PlatformView.Background = brush;
			else
				SetDefaultBackground(handler.PlatformView);
		}

		public static void MapHorizontalTextAlignment(PickerHandler handler, IPicker picker)
		{
			handler.PlatformView.HorizontalContentAlignment = picker.HorizontalTextAlignment switch
			{
				TextAlignment.Center => System.Windows.HorizontalAlignment.Center,
				TextAlignment.End => System.Windows.HorizontalAlignment.Right,
				_ => System.Windows.HorizontalAlignment.Left,
			};
		}

		public static void MapItems(PickerHandler handler, IPicker picker)
		{
			handler._updating = true;
			try
			{
				handler.PlatformView.Items.Clear();
				var count = picker.GetCount();
				for (int i = 0; i < count; i++)
				{
					handler.PlatformView.Items.Add(picker.GetItem(i));
				}
			}
			finally
			{
				handler._updating = false;
			}
		}
	}
}
