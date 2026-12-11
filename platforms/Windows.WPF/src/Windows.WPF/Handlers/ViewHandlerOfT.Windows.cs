#nullable enable
using System;
using System.Windows;
using Microsoft.Maui.Graphics;

namespace Microsoft.Maui.Handlers
{
	public abstract partial class WPFViewHandler<TVirtualView, TPlatformView> : ViewHandler<TVirtualView, TPlatformView>
		where TVirtualView : class, IView
		where TPlatformView : class
	{

		public override void PlatformArrange(Microsoft.Maui.Graphics.Rect rect)
		{
			var platformView = (ContainerView ?? PlatformView) as UIElement;

			if (platformView == null)
				return;

			if (rect.Width < 0 || rect.Height < 0)
				return;

			if (platformView.Dispatcher.CheckAccess())
			{
				ArrangeOnThread(platformView, rect);
			}
			else
			{
				platformView.Dispatcher.BeginInvoke(() => ArrangeOnThread(platformView, rect));
			}

			this.Invoke(nameof(IView.Frame), rect);
		}

		static void ArrangeOnThread(UIElement platformView, Microsoft.Maui.Graphics.Rect rect)
		{
			// The MAUI frame already excludes the view's Margin (the cross-platform layout applied it).
			// The native Margin is kept so native hosts (ScrollViewer, ListBoxItem, ...) honor it,
			// so inflate the arrange rect by it here; WPF then deflates it once (#963).
			// The Margin mapping writes to PlatformView; this reads it from the arranged element,
			// which is the same element as long as ContainerView is not used.
			// Clamp so WPF's Rect never sees a negative size (it throws). Inside cross-platform layouts
			// the native Margin only holds non-negative parts (see the Margin mapping), so this only
			// guards odd frames.
			var margin = (platformView as FrameworkElement)?.Margin ?? default;
			var wpfRect = new global::System.Windows.Rect(
				rect.X - margin.Left,
				rect.Y - margin.Top,
				Math.Max(0, rect.Width + margin.Left + margin.Right),
				Math.Max(0, rect.Height + margin.Top + margin.Bottom));

			platformView.Arrange(wpfRect);
		}

		public override Microsoft.Maui.Graphics.Size GetDesiredSize(double widthConstraint, double heightConstraint)
		{
			var platformView = (ContainerView ?? PlatformView) as FrameworkElement;

			if (platformView == null)
				return Graphics.Size.Zero;

			if (widthConstraint < 0 || heightConstraint < 0)
				return Graphics.Size.Zero;

			// GetDesiredSize must run on UI thread since it calls Measure
			if (!platformView.Dispatcher.CheckAccess())
			{
				return platformView.Dispatcher.Invoke(() => MeasureOnThread(platformView, widthConstraint, heightConstraint));
			}

			return MeasureOnThread(platformView, widthConstraint, heightConstraint);
		}

		static Graphics.Size MeasureOnThread(FrameworkElement platformView, double widthConstraint, double heightConstraint)
		{
			widthConstraint = AdjustForExplicitSize(widthConstraint, platformView.Width);
			heightConstraint = AdjustForExplicitSize(heightConstraint, platformView.Height);

			// MAUI constraints and desired sizes exclude the Margin, while WPF's DesiredSize includes
			// the native Margin. Translate both ways so the Margin is not counted twice (#963).
			var margin = platformView.Margin;
			var horizontalMargin = margin.Left + margin.Right;
			var verticalMargin = margin.Top + margin.Bottom;

			var measureConstraint = new global::System.Windows.Size(
				Math.Max(0, widthConstraint + horizontalMargin),
				Math.Max(0, heightConstraint + verticalMargin));

			platformView.Measure(measureConstraint);

			return new Graphics.Size(
				Math.Max(0, platformView.DesiredSize.Width - horizontalMargin),
				Math.Max(0, platformView.DesiredSize.Height - verticalMargin));
		}

		static double AdjustForExplicitSize(double externalConstraint, double explicitValue)
		{
			// Even with an explicit value specified, Windows will limit the size of the control to 
			// the size of the parent's explicit size. Since we want our controls to get their
			// explicit sizes regardless (and possibly exceed the size of their layouts), we need
			// to measure them at _at least_ their explicit size.

			if (double.IsNaN(explicitValue))
			{
				// NaN for an explicit height/width on Windows means "unspecified", so we just use the external value
				return externalConstraint;
			}

			// If the control's explicit height/width is larger than the containers, use the control's value
			return Math.Max(externalConstraint, explicitValue);
		}

		//protected override void SetupContainer()
		//{
		//	if (PlatformView == null || ContainerView != null)
		//		return;

		//	var oldParent = (Panel?)PlatformView.Parent;

		//	var oldIndex = oldParent?.Children.IndexOf(PlatformView);
		//	oldParent?.Children.Remove(PlatformView);

		//	ContainerView ??= new WrapperView();
		//	((WrapperView)ContainerView).Child = PlatformView;

		//	if (oldIndex is int idx && idx >= 0)
		//		oldParent?.Children.Insert(idx, ContainerView);
		//	else
		//		oldParent?.Children.Add(ContainerView);
		//}

		//protected override void RemoveContainer()
		//{
		//	if (PlatformView == null || ContainerView == null || PlatformView.Parent != ContainerView)
		//	{
		//		CleanupContainerView(ContainerView);
		//		ContainerView = null;
		//		return;
		//	}

		//	var oldParent = (Panel?)ContainerView.Parent;

		//	var oldIndex = oldParent?.Children.IndexOf(ContainerView);
		//	oldParent?.Children.Remove(ContainerView);

		//	CleanupContainerView(ContainerView);
		//	ContainerView = null;

		//	if (oldIndex is int idx && idx >= 0)
		//		oldParent?.Children.Insert(idx, PlatformView);
		//	else
		//		oldParent?.Children.Add(PlatformView);

		//	void CleanupContainerView(FrameworkElement? containerView)
		//	{
		//		if (containerView is WrapperView wrapperView)
		//		{
		//			wrapperView.Child = null;
		//			wrapperView.Dispose();
		//		}
		//	}
		//}
		protected WPFViewHandler(IPropertyMapper mapper, CommandMapper? commandMapper = null) : base(mapper, commandMapper)
		{
		}

		protected override void DisconnectHandler(TPlatformView platformView)
		{
			// Release the platform view first so focus moves raised by Unfocused callbacks can't be
			// attributed to the departing view; then, like WinUI, it can no longer hold focus.
			Microsoft.Maui.Platforms.Windows.WPF.FocusTracker.Unregister(platformView as System.Windows.DependencyObject, this);
			if (VirtualView is { IsFocused: true } view)
				Microsoft.Maui.Platforms.Windows.WPF.FocusTracker.ClearFocused(view, platformView as System.Windows.DependencyObject);

			base.DisconnectHandler(platformView);
		}
	}
}