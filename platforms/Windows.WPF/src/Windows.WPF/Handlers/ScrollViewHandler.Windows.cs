using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform;
using WScrollViewer = System.Windows.Controls.ScrollViewer;
using WScrollChangedEventArgs = System.Windows.Controls.ScrollChangedEventArgs;
using WScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility;
using WSize = System.Windows.Size;

namespace Microsoft.Maui.Handlers.WPF
{
	public partial class ScrollViewHandler : WPFViewHandler<IScrollView, WScrollViewer>, ICrossPlatformLayout
	{
		// Pending scroll requests are tracked per handler. Only the latest request is live: MAUI
		// keeps a single completion source per ScrollView, so ScrollFinished must only be raised
		// for the request that is current, never on behalf of an older or newer one.

		// Incremented for every request (and on view swap/disconnect) to invalidate older work.
		int _requestGeneration;
		// A request that arrived while layout was pending; replayed once layout has settled.
		ScrollToRequest? _deferredRequest;
		IScrollView? _deferredView;
		// The clamped target of the request that has been issued to the ScrollViewer.
		(double X, double Y)? _pendingTarget;
		IScrollView? _pendingView;
		// True from issuing scroll commands until layout settles; ScrollViewer may still hold them queued.
		bool _scrollCommandsQueued;
		// A viewer given an unclamped offset before it could lay out; the clamped offset is committed once it does.
		WScrollViewer? _commitViewer;
		bool _commitSettlePosted;
		// True while a swapped-in view is being rebound and its content is not mapped yet.
		bool _rebinding;
		// A request deferred while rebinding, to be replayed once rebinding finishes.
		bool _replayAfterRebind;

		protected override WScrollViewer CreatePlatformView()
		{
			return new WScrollViewer
			{
				HorizontalScrollBarVisibility = WScrollBarVisibility.Disabled,
				VerticalScrollBarVisibility = WScrollBarVisibility.Auto,
			};
		}

		protected override void ConnectHandler(WScrollViewer platformView)
		{
			base.ConnectHandler(platformView);
			platformView.ScrollChanged += OnScrollChanged;
		}

		public override void SetVirtualView(IView view)
		{
			// The typed VirtualView getter throws before the first view is set.
			IScrollView? superseded = null;
			WScrollViewer? resetViewer = null;
			var swapping = ((IElementHandler)this).VirtualView is { } oldView && !ReferenceEquals(oldView, view);
			if (swapping)
			{
				superseded = DetachPendingRequests();

				// The native viewer is reused and keeps the old view's offset, and scroll commands queued for the
				// old view would still move it. Queue the new view's own offset behind them. Do it before rebinding,
				// which raises HandlerChanged, so a scroll requested from there is queued after this reset.
				if (view is IScrollView newView && CurrentPlatformView is { } scrollViewer)
				{
					scrollViewer.ScrollToHorizontalOffset(Math.Max(0, newView.HorizontalOffset));
					scrollViewer.ScrollToVerticalOffset(Math.Max(0, newView.VerticalOffset));
					resetViewer = scrollViewer;
				}
			}

			// HandlerChanged is raised before the new view's content is mapped, so the viewer still shows the old
			// content even if layout is flushed there. Defer requests made then until the new content has laid out.
			var wasRebinding = _rebinding;
			_rebinding = wasRebinding || swapping;
			try
			{
				base.SetVirtualView(view);
			}
			finally
			{
				_rebinding = wasRebinding;

				// A request held while rebinding is replayed only now, so a dispatcher pump run from HandlerChanged
				// cannot replay it against the old content.
				if (!_rebinding && _replayAfterRebind)
				{
					_replayAfterRebind = false;
					if (_deferredRequest is not null)
					{
						if (CurrentPlatformView is { } viewer)
							PostDeferredReplay(viewer, _requestGeneration, attempts: 0);
						else
							CancelPendingRequests();
					}
				}
			}

			// The new content's range is not known yet, so the reset is unclamped; commit its clamp once laid out.
			// Requests made while rebinding are only replayed after layout, so they cannot race this.
			if (resetViewer is not null && ReferenceEquals(CurrentPlatformView, resetViewer))
				CommitOffsetWhenLaidOut(resetViewer);

			// Completing can run the old view's continuations inline; do it once the swap is done.
			superseded?.ScrollFinished();
		}

		protected override void DisconnectHandler(WScrollViewer platformView)
		{
			platformView.ScrollChanged -= OnScrollChanged;

			// Release the content so its native view can be re-parented elsewhere.
			if (GetContentPanel(platformView) is { } panel)
			{
				panel.Children.Clear();
				platformView.Content = null;
			}

			CancelPendingRequests();

			base.DisconnectHandler(platformView);
		}

		// Ends any outstanding request so its ScrollToAsync task does not hang.
		void CancelPendingRequests() => DetachPendingRequests()?.ScrollFinished();

		IScrollView? DetachPendingRequests()
		{
			_requestGeneration++;
			StopCommitOffsetWhenLaidOut();
			var view = _pendingView ?? _deferredView;
			_pendingTarget = null;
			_pendingView = null;
			_deferredRequest = null;
			_deferredView = null;
			return view;
		}

		void OnScrollChanged(object sender, WScrollChangedEventArgs e)
		{
			// ScrollChanged bubbles; ignore events raised by nested ScrollViewers.
			if (!ReferenceEquals(e.OriginalSource, sender) || sender is not WScrollViewer scrollViewer)
				return;

			// A request issued unclamped before the viewer could lay out has just been clamped, and ScrollViewer
			// raises this only once its command queue is empty. Commit the clamped offset before anything below
			// queues a command (which would dirty the layout) or a Scrolled subscriber changes the content.
			if (ReferenceEquals(_commitViewer, scrollViewer) && GetScrollInfo(scrollViewer) is { } info && IsLaidOut(scrollViewer, info))
			{
				StopCommitOffsetWhenLaidOut();
				CommitEffectiveOffset(info);
			}

			// ScrollContentPresenter clamps the offset it reports but keeps the requested one,
			// so after the content shrinks the old offset would come back once it grows again.
			// Commit the clamped value, as WinUI does.
			if (e.ExtentHeightChange < 0 || e.ViewportHeightChange > 0)
				scrollViewer.ScrollToVerticalOffset(e.VerticalOffset);
			if (e.ExtentWidthChange < 0 || e.ViewportWidthChange > 0)
				scrollViewer.ScrollToHorizontalOffset(e.HorizontalOffset);

			if (VirtualView is not { } scrollView)
				return;

			// Snapshot before publishing: Scrolled handlers may issue a new request re-entrantly,
			// and that request must not be completed by this event.
			var generation = _requestGeneration;
			var target = _pendingTarget;
			var pendingView = _pendingView;

			scrollView.HorizontalOffset = e.HorizontalOffset;
			scrollView.VerticalOffset = e.VerticalOffset;

			if (target is { } t && generation == _requestGeneration
				&& IsAt(e.HorizontalOffset, t.X) && IsAt(e.VerticalOffset, t.Y))
			{
				_pendingTarget = null;
				_pendingView = null;
				pendingView?.ScrollFinished();
			}
		}

		// PlatformView throws once the handler is disconnected.
		WScrollViewer? CurrentPlatformView => ((IElementHandler)this).PlatformView as WScrollViewer;

		static bool IsAt(double offset, double target) => Math.Abs(offset - target) < 0.5;

		public static void MapContent(ScrollViewHandler handler, IScrollView scrollView)
		{
			if (handler.MauiContext == null)
				return;

			var scrollViewer = handler.PlatformView;
			var panel = GetContentPanel(scrollViewer);

			if (scrollView.PresentedContent is not IView view)
			{
				panel?.Children.Clear();
				return;
			}

			if (view.ToPlatform(handler.MauiContext) is not UIElement platformContent)
				return;

			if (panel is null)
			{
				panel = new ScrollViewContentPanel(handler);
				scrollViewer.Content = panel;
			}

			if (panel.Children.Count == 1 && ReferenceEquals(panel.Children[0], platformContent))
				return;

			panel.Children.Clear();
			if (platformContent is FrameworkElement { Parent: Panel oldParent } && !ReferenceEquals(oldParent, panel))
				oldParent.Children.Remove(platformContent);
			panel.Children.Add(platformContent);
		}

		internal static void MapInvalidateMeasure(ScrollViewHandler handler, IScrollView scrollView, object? args)
		{
			if (handler.CurrentPlatformView is not { } scrollViewer)
				return;

			scrollViewer.InvalidateMeasure();
			GetContentPanel(scrollViewer)?.InvalidateMeasure();
		}

		public static void MapHorizontalScrollBarVisibility(ScrollViewHandler handler, IScrollView scrollView)
		{
			handler.PlatformView.HorizontalScrollBarVisibility = scrollView.HorizontalScrollBarVisibility switch
			{
				ScrollBarVisibility.Always => WScrollBarVisibility.Visible,
				ScrollBarVisibility.Never => WScrollBarVisibility.Hidden,
				ScrollBarVisibility.Default => WScrollBarVisibility.Auto,
				_ => WScrollBarVisibility.Disabled,
			};
		}

		public static void MapVerticalScrollBarVisibility(ScrollViewHandler handler, IScrollView scrollView)
		{
			handler.PlatformView.VerticalScrollBarVisibility = scrollView.VerticalScrollBarVisibility switch
			{
				ScrollBarVisibility.Always => WScrollBarVisibility.Visible,
				ScrollBarVisibility.Never => WScrollBarVisibility.Hidden,
				ScrollBarVisibility.Default => WScrollBarVisibility.Auto,
				_ => WScrollBarVisibility.Auto,
			};
		}

		public static void MapOrientation(ScrollViewHandler handler, IScrollView scrollView)
		{
			handler.PlatformView.HorizontalScrollBarVisibility = scrollView.Orientation == ScrollOrientation.Horizontal || scrollView.Orientation == ScrollOrientation.Both
				? WScrollBarVisibility.Auto
				: WScrollBarVisibility.Disabled;
		}

		public static void MapRequestScrollTo(ScrollViewHandler handler, IScrollView scrollView, object? args)
		{
			if (args is not ScrollToRequest request)
				return;

			if (handler.CurrentPlatformView is not { } scrollViewer)
			{
				scrollView.ScrollFinished();
				return;
			}

			// A new request supersedes any older pending or deferred one.
			handler._requestGeneration++;
			handler._pendingTarget = null;
			handler._pendingView = null;
			handler._deferredRequest = null;
			handler._deferredView = null;
			// Any pending clamp commit is left running: it only replaces a retained out-of-range offset with the
			// one shown, and stopping it would let that offset come back once the content grows.

			if (handler._rebinding || NeedsLayout(scrollViewer))
			{
				// The extent is stale (content just set or resized, or a scroll command is still
				// queued), so clamping now would use the wrong range. Replay once layout has settled.
				handler._deferredRequest = request;
				handler._deferredView = scrollView;
				if (handler._rebinding)
					handler._replayAfterRebind = true;
				else
					handler.PostDeferredReplay(scrollViewer, handler._requestGeneration, attempts: 0);
				return;
			}

			handler.IssueScroll(scrollViewer, scrollView, request);
		}

		// Layout runs at Render priority and ScrollViewer drains its queued scroll commands in its
		// own LayoutUpdated, so by the time a Loaded-priority callback runs both have completed.
		// A collapsed or detached viewer never lays out, hence the bounded number of retries.
		const int MaxLayoutWaits = 10;

		void PostDeferredReplay(WScrollViewer scrollViewer, int generation, int attempts)
		{
			scrollViewer.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
			{
				if (generation != _requestGeneration || _deferredRequest is not { } request || _deferredView is not { } view)
					return;

				if (!ReferenceEquals(CurrentPlatformView, scrollViewer))
				{
					CancelPendingRequests();
					return;
				}

				if (NeedsLayout(scrollViewer) && attempts < MaxLayoutWaits)
				{
					PostDeferredReplay(scrollViewer, generation, attempts + 1);
					return;
				}

				_deferredRequest = null;
				_deferredView = null;
				IssueScroll(scrollViewer, view, request);
			});
		}

		static IScrollInfo? GetScrollInfo(WScrollViewer scrollViewer) =>
			GetContentPanel(scrollViewer) is { } panel ? VisualTreeHelper.GetParent(panel) as IScrollInfo : null;

		void IssueScroll(WScrollViewer scrollViewer, IScrollView scrollView, ScrollToRequest request)
		{
			// The ScrollContentPresenter has the extent of the current layout pass; ScrollViewer's own
			// properties are only refreshed from it in its LayoutUpdated handler.
			var info = GetScrollInfo(scrollViewer);
			var scrollableWidth = info is null ? scrollViewer.ScrollableWidth : info.ExtentWidth - info.ViewportWidth;
			var scrollableHeight = info is null ? scrollViewer.ScrollableHeight : info.ExtentHeight - info.ViewportHeight;
			var currentX = info?.HorizontalOffset ?? scrollViewer.HorizontalOffset;
			var currentY = info?.VerticalOffset ?? scrollViewer.VerticalOffset;

			// Only reached with a dirty layout after the bounded wait (e.g. a collapsed or detached viewer).
			// The range is unknown then, so issue the request unclamped: WPF queues it in order with any later
			// native scroll command and clamps it at arrange. It also retains an out-of-range requested offset
			// and would jump there once the content grows, so commit the clamped offset after the first layout.
			var laidOut = IsLaidOut(scrollViewer, info);
			var horizontal = laidOut ? Math.Clamp(request.HorizontalOffset, 0, Math.Max(0, scrollableWidth)) : Math.Max(0, request.HorizontalOffset);
			var vertical = laidOut ? Math.Clamp(request.VerticalOffset, 0, Math.Max(0, scrollableHeight)) : Math.Max(0, request.VerticalOffset);

			// If an earlier request's commands may still be queued, the current offset is about to change,
			// so issue this request's commands after them rather than completing now.
			if (!_scrollCommandsQueued && laidOut && IsAt(currentX, horizontal) && IsAt(currentY, vertical))
			{
				// No ScrollChanged will follow, so complete the request now.
				scrollView.ScrollFinished();
				return;
			}

			var generation = _requestGeneration;
			_pendingTarget = (horizontal, vertical);
			_pendingView = scrollView;
			_scrollCommandsQueued = true;
			scrollViewer.ScrollToHorizontalOffset(horizontal);
			scrollViewer.ScrollToVerticalOffset(vertical);
			if (!laidOut)
				CommitOffsetWhenLaidOut(scrollViewer);

			// WPF scrolling is never animated, so ScrollChanged normally completes the request on the
			// next layout pass. If layout changes the range so the target is never reached, complete
			// it once layout has settled instead of leaving the task pending.
			PostCompletionFallback(scrollViewer, generation, attempts: 0);
		}

		// An empty viewer has no IScrollInfo; once laid out its range is simply zero.
		static bool IsLaidOut(WScrollViewer scrollViewer, IScrollInfo? info) =>
			!NeedsLayout(scrollViewer) && (info is not null || GetContentPanel(scrollViewer) is null);

		void CommitOffsetWhenLaidOut(WScrollViewer scrollViewer)
		{
			StopCommitOffsetWhenLaidOut();
			_commitViewer = scrollViewer;
			scrollViewer.LayoutUpdated += OnCommitViewerLayoutUpdated;
		}

		void StopCommitOffsetWhenLaidOut()
		{
			if (_commitViewer is { } viewer)
				viewer.LayoutUpdated -= OnCommitViewerLayoutUpdated;
			_commitViewer = null;
			_commitSettlePosted = false;
		}

		// Replaces the presenter's retained requested offset with the offset it computed at arrange. This never
		// moves the viewer and raises no ScrollChanged; it only stops a later, larger range from reaching the old
		// request.
		static void CommitEffectiveOffset(IScrollInfo info)
		{
			info.SetHorizontalOffset(info.HorizontalOffset);
			info.SetVerticalOffset(info.VerticalOffset);
		}

		// The presenter arranges the content panel right after clamping the pending request against the range
		// it is about to show. Commit that clamp there, before LayoutUpdated listeners (or anything else) can
		// change the range and let the retained raw request move further.
		// Known limitation: if the clamp equals the previously displayed offset, WPF reuses the panel's arrange,
		// so only the LayoutUpdated/ScrollChanged backstops commit; a native LayoutUpdated listener that grows
		// the content in that same pass, before those backstops run, can still move the view.
		void CommitClampFromArrange()
		{
			if (_commitViewer is { } scrollViewer && GetScrollInfo(scrollViewer) is { } info)
				CommitEffectiveOffset(info);
		}

		void OnCommitViewerLayoutUpdated(object? sender, EventArgs e)
		{
			if (_commitViewer is not { } scrollViewer)
				return;

			if (!ReferenceEquals(CurrentPlatformView, scrollViewer))
			{
				StopCommitOffsetWhenLaidOut();
				return;
			}

			var info = GetScrollInfo(scrollViewer);
			if (!IsLaidOut(scrollViewer, info))
				return;

			// ScrollViewer runs its queued commands from its own LayoutUpdated handler, one per pass, so the
			// request may not have run yet. Commit on every clean pass, synchronously so nothing can change the
			// range in between, and stop once layout has settled and every queued command has run.
			if (info is not null)
				CommitEffectiveOffset(info);

			if (_commitSettlePosted)
				return;
			_commitSettlePosted = true;
			scrollViewer.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
			{
				if (!ReferenceEquals(_commitViewer, scrollViewer) || !_commitSettlePosted)
					return;
				_commitSettlePosted = false;

				var settledInfo = GetScrollInfo(scrollViewer);
				if (!ReferenceEquals(CurrentPlatformView, scrollViewer))
				{
					StopCommitOffsetWhenLaidOut();
					return;
				}

				// Still dirty (e.g. hidden again): keep committing on the passes that follow.
				if (!IsLaidOut(scrollViewer, settledInfo))
					return;

				if (settledInfo is not null)
					CommitEffectiveOffset(settledInfo);
				StopCommitOffsetWhenLaidOut();
			});
		}

		void PostCompletionFallback(WScrollViewer scrollViewer, int generation, int attempts)
		{
			scrollViewer.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
			{
				if (generation != _requestGeneration)
					return;

				// Layout (Render priority) runs before Loaded callbacks; wait while it is still dirty.
				// Queued scroll commands keep the arrange invalid until they have all run.
				// After the bounded wait (a collapsed viewer never lays out) the request is completed rather
				// than left pending; its queued commands still apply once the viewer lays out again, so they
				// are still treated as queued (SetVirtualView neutralizes them on a view swap).
				var dirty = NeedsLayout(scrollViewer);
				if (dirty && attempts < MaxLayoutWaits)
				{
					PostCompletionFallback(scrollViewer, generation, attempts + 1);
					return;
				}

				if (!dirty)
					_scrollCommandsQueued = false;
				if (_pendingTarget is null)
					return;

				var view = _pendingView;
				_pendingTarget = null;
				_pendingView = null;
				view?.ScrollFinished();
			});
		}

		static bool NeedsLayout(WScrollViewer scrollViewer)
		{
			if (!scrollViewer.IsMeasureValid || !scrollViewer.IsArrangeValid)
				return true;

			if (GetContentPanel(scrollViewer) is not { } panel)
				return false;

			if (!panel.IsMeasureValid || !panel.IsArrangeValid)
				return true;

			foreach (UIElement child in panel.Children)
			{
				// WPF never lays out collapsed elements, so they stay dirty indefinitely.
				if (child.Visibility == System.Windows.Visibility.Collapsed)
					continue;
				if (!child.IsMeasureValid || !child.IsArrangeValid)
					return true;
			}

			return false;
		}

		static ScrollViewContentPanel? GetContentPanel(WScrollViewer scrollViewer) =>
			scrollViewer.Content as ScrollViewContentPanel;

		Graphics.Size ICrossPlatformLayout.CrossPlatformMeasure(double widthConstraint, double heightConstraint)
		{
			var scrollView = VirtualView;
			var padding = scrollView.Padding;
			var presentedContent = scrollView.PresentedContent;

			if (presentedContent is null)
				return new Graphics.Size(padding.HorizontalThickness, padding.VerticalThickness);

			// Measure the content without the padding, then add the padding back.
			var result = (scrollView as ICrossPlatformLayout).CrossPlatformMeasure(
				widthConstraint - padding.HorizontalThickness,
				heightConstraint - padding.VerticalThickness);

			var fullSize = new Graphics.Size(result.Width + padding.HorizontalThickness, result.Height + padding.VerticalThickness);

			if (double.IsInfinity(widthConstraint))
				widthConstraint = result.Width;
			if (double.IsInfinity(heightConstraint))
				heightConstraint = result.Height;

			// Fill content stretches to at least the viewport (same as WinUI's AdjustForFill).
			if (presentedContent.HorizontalLayoutAlignment == Primitives.LayoutAlignment.Fill)
				fullSize.Width = Math.Max(fullSize.Width, widthConstraint);
			if (presentedContent.VerticalLayoutAlignment == Primitives.LayoutAlignment.Fill)
				fullSize.Height = Math.Max(fullSize.Height, heightConstraint);

			return fullSize;
		}

		Graphics.Size ICrossPlatformLayout.CrossPlatformArrange(Graphics.Rect bounds) =>
			(VirtualView as ICrossPlatformLayout).CrossPlatformArrange(bounds);

		/// <summary>
		/// Hosts the ScrollView content inside the WPF ScrollViewer so the content is measured
		/// and arranged by MAUI (which sets its Frame, alignment and margins) instead of by
		/// WPF's ScrollContentPresenter.
		/// </summary>
		sealed class ScrollViewContentPanel : Panel
		{
			readonly WeakReference<ScrollViewHandler> _handler;

			public ScrollViewContentPanel(ScrollViewHandler handler) => _handler = new(handler);

			ICrossPlatformLayout? Layout =>
				_handler.TryGetTarget(out var handler) && handler.VirtualView is not null ? handler : null;

			protected override WSize MeasureOverride(WSize availableSize)
			{
				if (Layout is not { } layout)
					return base.MeasureOverride(availableSize);

				var size = layout.CrossPlatformMeasure(availableSize.Width, availableSize.Height);
				var result = new WSize(Math.Max(0, size.Width), Math.Max(0, size.Height));

				// WPF requires each child to be measured; MAUI skips some (e.g. collapsed content).
				foreach (UIElement child in InternalChildren)
				{
					if (!child.IsMeasureValid)
						child.Measure(result);
				}

				return result;
			}

			protected override WSize ArrangeOverride(WSize finalSize)
			{
				if (_handler.TryGetTarget(out var handler))
					handler.CommitClampFromArrange();

				if (Layout is not { } layout)
					return base.ArrangeOverride(finalSize);

				layout.CrossPlatformArrange(new Graphics.Rect(0, 0, finalSize.Width, finalSize.Height));
				return finalSize;
			}
		}
	}
}