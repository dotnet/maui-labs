using WButton = System.Windows.Controls.Button;

namespace Microsoft.Maui.Handlers.WPF
{
	public partial class ButtonHandler : WPFViewHandler<IButton, WButton>
	{
		System.Windows.Controls.StackPanel? _fontImagePanel;
		System.Windows.Controls.Image? _fontImage;
		System.Windows.Controls.TextBlock? _fontImageLabel;

		// WinUI's default Button padding and corner radius, used when MAUI leaves them unset.
		internal static readonly System.Windows.Thickness DefaultPadding = new(11, 5, 11, 6);
		internal static readonly System.Windows.CornerRadius DefaultCornerRadius = new(4);

		internal static readonly System.Windows.DependencyProperty CornerRadiusProperty =
			System.Windows.DependencyProperty.RegisterAttached(
				"CornerRadius", typeof(System.Windows.CornerRadius), typeof(ButtonHandler),
				new System.Windows.PropertyMetadata(DefaultCornerRadius));

		static readonly System.Windows.Media.SolidColorBrush HoverOverlayBrush = CreateFrozenBrush(System.Windows.Media.Colors.Black);

		static System.Windows.Media.SolidColorBrush CreateFrozenBrush(System.Windows.Media.Color color)
		{
			var brush = new System.Windows.Media.SolidColorBrush(color);
			brush.Freeze();
			return brush;
		}

		protected override WButton CreatePlatformView() => new WButton
		{
			Template = CreateButtonTemplate(),
			Padding = DefaultPadding,
		};

		// The Aero2 template replaces Background/BorderBrush on hover, press and disable, so a
		// MAUI BackgroundColor (e.g. navy with white text) turned light blue on hover. This
		// template keeps the app's brushes and expresses interaction states as an overlay.
		internal static System.Windows.Controls.ControlTemplate CreateButtonTemplate()
		{
			var template = new System.Windows.Controls.ControlTemplate(typeof(WButton));

			var cornerRadiusBinding = new System.Windows.Data.Binding
			{
				Path = new System.Windows.PropertyPath("(0)", CornerRadiusProperty),
				RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent,
			};

			var border = new System.Windows.FrameworkElementFactory(typeof(System.Windows.Controls.Border), "Bd");
			border.SetValue(System.Windows.Controls.Border.BackgroundProperty, new System.Windows.TemplateBindingExtension(System.Windows.Controls.Control.BackgroundProperty));
			border.SetValue(System.Windows.Controls.Border.BorderBrushProperty, new System.Windows.TemplateBindingExtension(System.Windows.Controls.Control.BorderBrushProperty));
			border.SetValue(System.Windows.Controls.Border.BorderThicknessProperty, new System.Windows.TemplateBindingExtension(System.Windows.Controls.Control.BorderThicknessProperty));
			border.SetBinding(System.Windows.Controls.Border.CornerRadiusProperty, cornerRadiusBinding);
			border.SetValue(System.Windows.UIElement.SnapsToDevicePixelsProperty, true);

			var grid = new System.Windows.FrameworkElementFactory(typeof(System.Windows.Controls.Grid));

			var overlay = new System.Windows.FrameworkElementFactory(typeof(System.Windows.Controls.Border), "Overlay");
			overlay.SetValue(System.Windows.Controls.Border.BackgroundProperty, HoverOverlayBrush);
			overlay.SetValue(System.Windows.UIElement.OpacityProperty, 0.0);
			overlay.SetValue(System.Windows.UIElement.IsHitTestVisibleProperty, false);
			overlay.SetBinding(System.Windows.Controls.Border.CornerRadiusProperty, cornerRadiusBinding);

			var presenter = new System.Windows.FrameworkElementFactory(typeof(System.Windows.Controls.ContentPresenter));
			presenter.SetValue(System.Windows.FrameworkElement.MarginProperty, new System.Windows.TemplateBindingExtension(System.Windows.Controls.Control.PaddingProperty));
			presenter.SetValue(System.Windows.FrameworkElement.HorizontalAlignmentProperty, new System.Windows.TemplateBindingExtension(System.Windows.Controls.Control.HorizontalContentAlignmentProperty));
			presenter.SetValue(System.Windows.FrameworkElement.VerticalAlignmentProperty, new System.Windows.TemplateBindingExtension(System.Windows.Controls.Control.VerticalContentAlignmentProperty));
			presenter.SetValue(System.Windows.Controls.ContentPresenter.RecognizesAccessKeyProperty, false);
			presenter.SetValue(System.Windows.UIElement.SnapsToDevicePixelsProperty, true);

			grid.AppendChild(overlay);
			grid.AppendChild(presenter);
			border.AppendChild(grid);
			template.VisualTree = border;

			var hover = new System.Windows.Trigger { Property = System.Windows.UIElement.IsMouseOverProperty, Value = true };
			hover.Setters.Add(new System.Windows.Setter(System.Windows.UIElement.OpacityProperty, 0.08, "Overlay"));
			template.Triggers.Add(hover);

			var pressed = new System.Windows.Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
			pressed.Setters.Add(new System.Windows.Setter(System.Windows.UIElement.OpacityProperty, 0.16, "Overlay"));
			template.Triggers.Add(pressed);

			var disabled = new System.Windows.Trigger { Property = System.Windows.UIElement.IsEnabledProperty, Value = false };
			disabled.Setters.Add(new System.Windows.Setter(System.Windows.UIElement.OpacityProperty, 0.45, "Bd"));
			template.Triggers.Add(disabled);

			return template;
		}

		protected override void ConnectHandler(WButton platformView)
		{
			base.ConnectHandler(platformView);
			platformView.Click += OnClick;
		}

		protected override void DisconnectHandler(WButton platformView)
		{
			platformView.Click -= OnClick;
			base.DisconnectHandler(platformView);
		}

		void OnClick(object sender, System.Windows.RoutedEventArgs e)
		{
			try
			{
				VirtualView?.Clicked();
				VirtualView?.Released();
			}
			catch (System.InvalidOperationException) { }
		}

		static System.Windows.Media.SolidColorBrush? ToBrush(Microsoft.Maui.Graphics.Color? color)
		{
			if (color == null) return null;
			return new System.Windows.Media.SolidColorBrush(
				System.Windows.Media.Color.FromArgb(
					(byte)(color.Alpha * 255), (byte)(color.Red * 255),
					(byte)(color.Green * 255), (byte)(color.Blue * 255)));
		}

		public static void MapText(ButtonHandler handler, IButton button)
		{
			if (handler._fontImageLabel != null &&
				ReferenceEquals(handler.PlatformView.Content, handler._fontImagePanel) &&
				button is Microsoft.Maui.Controls.Button mauiButton && mauiButton.ImageSource is IFontImageSource)
			{
				handler._fontImageLabel.Text = mauiButton.Text ?? string.Empty;
				handler.UpdateFontImageSpacing(mauiButton);
				return;
			}
			MapImageSource(handler, button);
		}

		public static void MapTextColor(ButtonHandler handler, IButton button)
		{
			if (button is ITextStyle ts)
			{
				var brush = ToBrush(ts.TextColor);
				if (brush != null)
					handler.PlatformView.Foreground = brush;
			}
		}

		public static void MapFont(ButtonHandler handler, IButton button)
		{
			if (button is not ITextStyle textStyle)
				return;

			if (textStyle.Font.Size > 0)
				handler.PlatformView.FontSize = textStyle.Font.Size;

			handler.PlatformView.FontWeight = textStyle.Font.Weight >= FontWeight.Bold
				? System.Windows.FontWeights.Bold
				: System.Windows.FontWeights.Normal;

			handler.PlatformView.FontStyle =
				(textStyle.Font.Slant == FontSlant.Italic || textStyle.Font.Slant == FontSlant.Oblique)
					? System.Windows.FontStyles.Italic
					: System.Windows.FontStyles.Normal;

			Microsoft.Maui.Platforms.Windows.WPF.WPFFontManager.ApplyFontFamily(handler.PlatformView, textStyle.Font, handler.MauiContext);
		}

		public static void MapCharacterSpacing(ButtonHandler handler, IButton button)
		{
			// WPF Button does not have a direct CharacterSpacing property.
		}

		public static void MapPadding(ButtonHandler handler, IButton button)
		{
			var padding = button.Padding;
			handler.PlatformView.Padding = padding.IsNaN
				? DefaultPadding
				: new System.Windows.Thickness(
					double.IsNaN(padding.Left) ? DefaultPadding.Left : padding.Left,
					double.IsNaN(padding.Top) ? DefaultPadding.Top : padding.Top,
					double.IsNaN(padding.Right) ? DefaultPadding.Right : padding.Right,
					double.IsNaN(padding.Bottom) ? DefaultPadding.Bottom : padding.Bottom);
		}

		public static void MapImageSource(ButtonHandler handler, IButton button)
		{
			var text = (button as IText)?.Text ?? string.Empty;
			if (button is not Microsoft.Maui.Controls.Button mauiButton ||
				mauiButton.ImageSource is not IFontImageSource source)
			{
				handler._fontImagePanel = null;
				handler._fontImage = null;
				handler._fontImageLabel = null;
				handler.PlatformView.Content = text;
				return;
			}

			var image = new System.Windows.Controls.Image
			{
				Source = Microsoft.Maui.Platforms.Windows.WPF.FontImageSourceHelper.RenderGlyph(source, handler.MauiContext),
				Stretch = System.Windows.Media.Stretch.None,
				VerticalAlignment = System.Windows.VerticalAlignment.Center,
				HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
			};
			var label = new System.Windows.Controls.TextBlock
			{
				Text = text,
				VerticalAlignment = System.Windows.VerticalAlignment.Center,
				HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
			};
			var layout = mauiButton.ContentLayout;
			var position = layout.Position;
			var vertical = position is Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Top
				or Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Bottom;
			var imageFirst = position is Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Left
				or Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Top;
			var panel = new System.Windows.Controls.StackPanel
			{
				Orientation = vertical ? System.Windows.Controls.Orientation.Vertical : System.Windows.Controls.Orientation.Horizontal,
			};
			panel.Children.Add(imageFirst ? image : label);
			panel.Children.Add(imageFirst ? label : image);
			handler._fontImagePanel = panel;
			handler._fontImage = image;
			handler._fontImageLabel = label;
			handler.UpdateFontImageSpacing(mauiButton);
			handler.PlatformView.Content = panel;
		}

		void UpdateFontImageSpacing(Microsoft.Maui.Controls.Button button)
		{
			if (_fontImage == null)
				return;
			var layout = button.ContentLayout;
			var position = layout.Position;
			var vertical = position is Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Top
				or Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Bottom;
			var imageFirst = position is Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Left
				or Microsoft.Maui.Controls.Button.ButtonContentLayout.ImagePosition.Top;
			var spacing = string.IsNullOrEmpty(button.Text) || _fontImage.Source == null ? 0 : layout.Spacing;
			_fontImage.Margin = vertical
				? new System.Windows.Thickness(0, imageFirst ? 0 : spacing, 0, imageFirst ? spacing : 0)
				: new System.Windows.Thickness(imageFirst ? 0 : spacing, 0, imageFirst ? spacing : 0, 0);
		}

		public static void MapBackground(ButtonHandler handler, IButton button)
		{
			var brush = Microsoft.Maui.Controls.Hosting.WPF.AppHostBuilderExtensions.ConvertPaintToBrush(button.Background);
			if (brush != null)
				handler.PlatformView.Background = brush;
			else
				handler.PlatformView.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
		}

		public static void MapStrokeColor(ButtonHandler handler, IButton button)
		{
			if (button is IButtonStroke bs)
			{
				var brush = ToBrush(bs.StrokeColor);
				if (brush != null)
					handler.PlatformView.BorderBrush = brush;
			}
		}

		public static void MapStrokeThickness(ButtonHandler handler, IButton button)
		{
			if (button is IButtonStroke bs && bs.StrokeThickness >= 0)
				handler.PlatformView.BorderThickness = new System.Windows.Thickness(bs.StrokeThickness);
		}

		public static void MapCornerRadius(ButtonHandler handler, IButton button)
		{
			if (button is IButtonStroke bs && bs.CornerRadius >= 0)
				handler.PlatformView.SetValue(CornerRadiusProperty, new System.Windows.CornerRadius(bs.CornerRadius));
			else
				handler.PlatformView.ClearValue(CornerRadiusProperty);
		}
	}
}
