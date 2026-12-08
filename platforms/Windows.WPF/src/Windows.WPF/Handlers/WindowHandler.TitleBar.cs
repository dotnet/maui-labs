using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Shell;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Windows.WPF;

namespace Microsoft.Maui.Handlers.WPF
{
	public partial class WindowHandler
	{
		ITitleBar? _titleBar;
		readonly List<DependencyObject> _titleBarPassthrough = new();

		// Window.TitleBar (D31): WinUI hosts the bar in the window caption; it was ignored here.
		public static void MapTitleBar(WindowHandler handler, IWindow window)
		{
			if (handler.PlatformView is not { } platformWindow || handler.MauiContext is not { } context)
				return;

			var titleBarView = (window as Microsoft.Maui.Controls.Window)?.TitleBar as ITitleBar;
			handler.SetTitleBarSubscription(titleBarView, platformWindow);

			if (titleBarView is not { } titleBar)
			{
				WindowTitleBarHost.Detach(platformWindow);
				handler.SetTitleBarBody(null);
				return;
			}

			var host = WindowTitleBarHost.Attach(platformWindow);
			host.Bar.Content = (FrameworkElement)titleBar.ToPlatform(context);
			handler.SetTitleBarBody(host.BodyHost);
			handler.UpdateTitleBarBackground();
			handler.UpdateTitleBarPassthrough();
		}

		FrameworkElement? _titleBarBody;

		// The content is arranged to the body below the title row, which changes size with
		// the row as well as with the window.
		void SetTitleBarBody(FrameworkElement? body)
		{
			if (ReferenceEquals(_titleBarBody, body))
				return;
			if (_titleBarBody != null)
				_titleBarBody.SizeChanged -= OnTitleBarBodySizeChanged;
			_titleBarBody = body;
			if (body != null)
				body.SizeChanged += OnTitleBarBodySizeChanged;
			if (PlatformView is { } window)
				UpdateVirtualViewFrame(window);
		}

		void OnTitleBarBodySizeChanged(object sender, SizeChangedEventArgs e)
		{
			if (PlatformView is { } window)
				UpdateVirtualViewFrame(window);
		}

		void SetTitleBarSubscription(ITitleBar? titleBar, System.Windows.Window platformWindow)
		{
			if (ReferenceEquals(_titleBar, titleBar))
				return;
			if (_titleBar is { } oldTitleBar)
			{
				if (oldTitleBar is INotifyPropertyChanged oldBar)
					oldBar.PropertyChanged -= OnTitleBarPropertyChanged;
				ClearTitleBarPassthrough();
				if (platformWindow.Content is WindowTitleBarHost host)
					host.Bar.Content = null;
				oldTitleBar.Handler?.DisconnectHandler();
			}
			_titleBar = titleBar;
			if (titleBar is INotifyPropertyChanged newBar)
				newBar.PropertyChanged += OnTitleBarPropertyChanged;
		}

		void OnTitleBarPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is "Background" or "BackgroundColor")
				UpdateTitleBarBackground();
			// Content, LeadingContent and TrailingContent are added to PassthroughElements
			// when set; re-mark them once their platform views exist. The view's own
			// background mapping runs after this event, so it is cleared afterwards too.
			PlatformView?.Dispatcher.BeginInvoke(new Action(() =>
			{
				UpdateTitleBarPassthrough();
				ClearTitleBarOwnBackground();
			}), System.Windows.Threading.DispatcherPriority.Loaded);
		}

		void UpdateTitleBarBackground()
		{
			if (_titleBar is { } titleBar && PlatformView?.Content is WindowTitleBarHost host)
				host.SetCaptionBackground(Microsoft.Maui.Controls.Hosting.WPF.AppHostBuilderExtensions.ConvertPaintToBrush(titleBar.Background));
			ClearTitleBarOwnBackground();
		}

		// The host paints the whole title row; painting the bar as well would darken a
		// translucent brush under the content and leave it behind when cleared.
		void ClearTitleBarOwnBackground()
		{
			switch (_titleBar?.Handler?.PlatformView)
			{
				case System.Windows.Controls.Control control:
					control.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
					break;
				case System.Windows.Controls.Panel panel:
					panel.ClearValue(System.Windows.Controls.Panel.BackgroundProperty);
					break;
			}
		}

		// Inside the caption, WindowChrome swallows input as a drag area; WinUI only does
		// that for the parts of the bar that are not passthrough elements.
		void UpdateTitleBarPassthrough()
		{
			ClearTitleBarPassthrough();
			if (_titleBar is not { } titleBar)
				return;

			foreach (var element in titleBar.PassthroughElements ?? (IList<IView>)Array.Empty<IView>())
			{
				var view = element is IContentView { PresentedContent: { } presented } ? presented : element;
				MarkPassthrough(view.Handler?.PlatformView as DependencyObject);
				if (!ReferenceEquals(view, element))
					MarkPassthrough(element.Handler?.PlatformView as DependencyObject);
			}
		}

		void MarkPassthrough(DependencyObject? platformView)
		{
			if (platformView is not IInputElement input)
				return;
			WindowChrome.SetIsHitTestVisibleInChrome(input, true);
			_titleBarPassthrough.Add(platformView);
		}

		void ClearTitleBarPassthrough()
		{
			foreach (var element in _titleBarPassthrough)
				element.ClearValue(WindowChrome.IsHitTestVisibleInChromeProperty);
			_titleBarPassthrough.Clear();
		}

		void DisconnectTitleBar(System.Windows.Window platformView)
		{
			SetTitleBarSubscription(null, platformView);
			WindowTitleBarHost.Detach(platformView);
			if (_titleBarBody != null)
				_titleBarBody.SizeChanged -= OnTitleBarBodySizeChanged;
			_titleBarBody = null;
		}
	}
}
