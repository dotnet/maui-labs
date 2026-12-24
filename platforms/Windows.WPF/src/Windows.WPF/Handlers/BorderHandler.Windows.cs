using System;
using System.Windows;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Windows.WPF;
using WBorder = System.Windows.Controls.Border;

namespace Microsoft.Maui.Handlers.WPF
{
	public partial class BorderHandler : WPFViewHandler<IBorderView, WBorder>
	{
		MauiBorderView? _borderView;
		ContentPanel? _contentPanel;

		// MAUI's Border layout already includes Padding and StrokeThickness, so the native view must
		// not inset the content again. MauiBorderView draws the background and stroke from the
		// border shape without a layout inset and clips the content inside the stroke (#963).
		protected override WBorder CreatePlatformView()
		{
			_borderView = new MauiBorderView();
			_contentPanel = _borderView.ContentPanel;
			return _borderView;
		}

		public override void SetVirtualView(IView view)
		{
			base.SetVirtualView(view);

			if (_contentPanel != null)
			{
				_contentPanel.CrossPlatformMeasure = VirtualView.CrossPlatformMeasure;
				_contentPanel.CrossPlatformArrange = VirtualView.CrossPlatformArrange;
				if (_borderView != null)
					_borderView.VirtualBorder = VirtualView;

				// Re-run MapContent since it ran during base.SetVirtualView
				// before _contentPanel was fully set up
				MapContent(this, (IBorderView)view);
			}
		}

		protected override void DisconnectHandler(WBorder platformView)
		{
			if (_borderView != null)
				_borderView.VirtualBorder = null;

			base.DisconnectHandler(platformView);
		}

		public static void MapContent(BorderHandler handler, IBorderView border)
		{
			if (handler.MauiContext == null || handler._contentPanel == null) return;

			handler._contentPanel.Children.Clear();

			if (border.PresentedContent is IView view)
			{
				handler._contentPanel.Children.Add((UIElement)view.ToPlatform(handler.MauiContext));
			}
			else if (border is Microsoft.Maui.Controls.Border mauiBorder && mauiBorder.Content is IView contentView)
			{
				handler._contentPanel.Children.Add((UIElement)contentView.ToPlatform(handler.MauiContext));
			}
		}

		static void UpdateBorder(BorderHandler handler) => handler._borderView?.InvalidateBorder();

		public static void MapStroke(BorderHandler handler, IBorderView border) => UpdateBorder(handler);

		public static void MapStrokeThickness(BorderHandler handler, IBorderView border) => UpdateBorder(handler);

		public static void MapStrokeShape(BorderHandler handler, IBorderView border) => UpdateBorder(handler);

		public static void MapBackground(BorderHandler handler, IBorderView border) => UpdateBorder(handler);

		public static void MapPadding(BorderHandler handler, IBorderView border)
		{
			// Padding is applied by MAUI's cross-platform layout; the native Border must not add it again.
		}

		public static void MapStrokeDashPattern(BorderHandler handler, IBorderView border) => UpdateBorder(handler);

		public static void MapStrokeDashOffset(BorderHandler handler, IBorderView border) => UpdateBorder(handler);

		public static void MapStrokeMiterLimit(BorderHandler handler, IBorderView border) => UpdateBorder(handler);

		public static void MapStrokeLineCap(BorderHandler handler, IBorderView border) => UpdateBorder(handler);

		public static void MapStrokeLineJoin(BorderHandler handler, IBorderView border) => UpdateBorder(handler);
	}
}