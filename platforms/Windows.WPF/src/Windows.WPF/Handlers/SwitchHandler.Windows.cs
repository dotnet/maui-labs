using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using WBorder = System.Windows.Controls.Border;
using WTrigger = System.Windows.Trigger;
using WSetter = System.Windows.Setter;
using WColors = System.Windows.Media.Colors;

namespace Microsoft.Maui.Handlers.WPF
{
	public partial class SwitchHandler : WPFViewHandler<ISwitch, ToggleButton>
	{
		static readonly System.Windows.Media.SolidColorBrush DefaultTrackOff = CreateFrozenBrush(System.Windows.Media.Color.FromRgb(200, 200, 200));
		static readonly System.Windows.Media.SolidColorBrush DefaultTrackOn = CreateFrozenBrush(System.Windows.Media.Color.FromRgb(76, 175, 80));
		static readonly System.Windows.Media.SolidColorBrush ThumbBrush = CreateFrozenBrush(WColors.White);
		static readonly DependencyProperty TrackBrushProperty = DependencyProperty.RegisterAttached(
			"TrackBrush", typeof(System.Windows.Media.Brush), typeof(SwitchHandler), new PropertyMetadata(DefaultTrackOff));
		static readonly DependencyProperty ThumbBrushProperty = DependencyProperty.RegisterAttached(
			"ThumbBrush", typeof(System.Windows.Media.Brush), typeof(SwitchHandler), new PropertyMetadata(ThumbBrush));

		static System.Windows.Media.SolidColorBrush CreateFrozenBrush(System.Windows.Media.Color color)
		{
			var brush = new System.Windows.Media.SolidColorBrush(color);
			brush.Freeze();
			return brush;
		}

		protected override ToggleButton CreatePlatformView()
		{
			var toggle = new ToggleButton
			{
				Width = 40,
				Height = 40,
				// MAUI arranges the switch into its full layout slot; keep the fixed-size
				// toggle at the leading edge like WinUI instead of centering it.
				HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
				VerticalAlignment = System.Windows.VerticalAlignment.Center,
				Padding = new System.Windows.Thickness(0),
				Template = CreateSwitchTemplate(),
			};
			return toggle;
		}

		static System.Windows.Controls.ControlTemplate CreateSwitchTemplate()
		{
			var template = new System.Windows.Controls.ControlTemplate(typeof(ToggleButton));
			var borderFactory = new FrameworkElementFactory(typeof(WBorder));
			borderFactory.SetValue(WBorder.CornerRadiusProperty, new global::System.Windows.CornerRadius(10));
			borderFactory.SetBinding(WBorder.BackgroundProperty, new System.Windows.Data.Binding
			{
				Path = new PropertyPath("(0)", TrackBrushProperty),
				RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent,
			});
			borderFactory.Name = "TrackBorder";
			// WinUI's ToggleSwitch reserves a 40x40 footprint around a 40x20 track.
			borderFactory.SetValue(FrameworkElement.WidthProperty, 40.0);
			borderFactory.SetValue(FrameworkElement.HeightProperty, 20.0);
			borderFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);

			var canvas = new FrameworkElementFactory(typeof(Canvas));
			canvas.SetValue(Canvas.HeightProperty, 14.0);
			canvas.SetValue(Canvas.WidthProperty, 34.0);
			canvas.SetValue(FrameworkElement.MarginProperty, new System.Windows.Thickness(3));

			var thumb = new FrameworkElementFactory(typeof(Ellipse));
			thumb.SetValue(Ellipse.WidthProperty, 14.0);
			thumb.SetValue(Ellipse.HeightProperty, 14.0);
			thumb.SetBinding(Ellipse.FillProperty, new System.Windows.Data.Binding
			{
				Path = new PropertyPath("(0)", ThumbBrushProperty),
				RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent,
			});
			thumb.SetValue(Canvas.LeftProperty, 0.0);
			thumb.Name = "Thumb";

			canvas.AppendChild(thumb);
			borderFactory.AppendChild(canvas);
			var root = new FrameworkElementFactory(typeof(System.Windows.Controls.Grid));
			// Transparent rather than null so the whole footprint toggles, like WinUI.
			root.SetValue(System.Windows.Controls.Panel.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
			root.AppendChild(borderFactory);
			template.VisualTree = root;

			// Checked trigger - move thumb right and change color
			var checkedTrigger = new WTrigger { Property = ToggleButton.IsCheckedProperty, Value = true };
			checkedTrigger.Setters.Add(new WSetter(Canvas.LeftProperty, 20.0, "Thumb"));
			template.Triggers.Add(checkedTrigger);

			return template;
		}

		protected override void ConnectHandler(ToggleButton platformView)
		{
			base.ConnectHandler(platformView);
			platformView.Checked += OnToggled;
			platformView.Unchecked += OnToggled;
		}

		protected override void DisconnectHandler(ToggleButton platformView)
		{
			platformView.Checked -= OnToggled;
			platformView.Unchecked -= OnToggled;
			base.DisconnectHandler(platformView);
		}

		void OnToggled(object sender, RoutedEventArgs e)
		{
			if (VirtualView == null) return;
			VirtualView.IsOn = PlatformView.IsChecked ?? false;
		}

		public static void MapIsOn(SwitchHandler handler, ISwitch @switch)
		{
			if (handler.PlatformView.IsChecked != @switch.IsOn)
				handler.PlatformView.IsChecked = @switch.IsOn;
			MapTrackColor(handler, @switch);
		}

		public static void MapTrackColor(SwitchHandler handler, ISwitch @switch)
		{
			handler.PlatformView.SetValue(TrackBrushProperty,
				ToBrush(@switch.TrackColor) ?? (@switch.IsOn ? DefaultTrackOn : DefaultTrackOff));
		}

		public static void MapThumbColor(SwitchHandler handler, ISwitch @switch)
		{
			handler.PlatformView.SetValue(ThumbBrushProperty, ToBrush(@switch.ThumbColor) ?? ThumbBrush);
		}

		static System.Windows.Media.SolidColorBrush? ToBrush(Microsoft.Maui.Graphics.Color? color)
		{
			if (color == null) return null;
			return new System.Windows.Media.SolidColorBrush(
				System.Windows.Media.Color.FromArgb(
					(byte)(color.Alpha * 255), (byte)(color.Red * 255),
					(byte)(color.Green * 255), (byte)(color.Blue * 255)));
		}
	}
}
