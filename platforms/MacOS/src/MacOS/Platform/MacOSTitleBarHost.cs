using AppKit;
using CoreGraphics;
using Foundation;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

/// <summary>
/// Hosts a window <c>TitleBar</c>, either inline at the top of the window content or as the view of a bottom titlebar
/// accessory. Clicks inside a passthrough element reach it; anything else on the band drags the window, and a
/// double-click applies the system's titlebar double-click action, which AppKit doesn't apply to content views.
/// </summary>
internal sealed class MacOSTitleBarHost : NSView
{
	readonly WeakReference<MacOSTitleBarController> _controller;
	NSView? _content;

	public MacOSTitleBarHost(MacOSTitleBarController controller)
	{
		_controller = new(controller);
		WantsLayer = true;
	}

	public override bool IsFlipped => true;

	internal NSView? Content
	{
		get => _content;
		set
		{
			if (ReferenceEquals(_content, value))
				return;
			if (_content?.Superview == this)
				_content.RemoveFromSuperview();
			_content = value;
			if (value != null)
			{
				value.RemoveFromSuperview();
				value.AutoresizingMask = NSViewResizingMask.NotSizable;
				AddSubview(value);
			}
			NeedsLayout = true;
		}
	}

	public override void SetFrameSize(CGSize newSize)
	{
		var changed = Frame.Size != newSize;
		base.SetFrameSize(newSize);
		if (changed)
			NeedsLayout = true;
	}

	public override void Layout()
	{
		base.Layout();
		try
		{
			if (_controller.TryGetTarget(out var controller))
				controller.ArrangeContent(this);
		}
		catch (Exception ex)
		{
			// AppKit retries Layout() when exceptions escape it.
			Console.Error.WriteLine($"[MacOSTitleBarHost.Layout] {ex}");
		}
	}

	public override NSView? HitTest(CGPoint point)
	{
		var hit = base.HitTest(point);
		if (hit == null)
			return null;
		if (hit != this && _controller.TryGetTarget(out var controller) && controller.IsPassthrough(hit))
			return hit;
		return this;
	}

	// The first click on an inactive window's titlebar drags it; the band behaves the same.
	public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

	public override bool MouseDownCanMoveWindow => false;

	public override void MouseDown(NSEvent theEvent)
	{
		if (Window is not { } window)
			return;

		if (theEvent.ClickCount == 2)
		{
			PerformDoubleClickAction(window, ResolveDoubleClickAction(NSUserDefaults.StandardUserDefaults));
			return;
		}

		if (theEvent.ClickCount == 1)
			window.PerformWindowDrag(theEvent);
	}

	internal enum DoubleClickAction { Zoom, Minimize, None }

	/// <summary>
	/// Reads the "Double-click a window's title bar to" setting. <c>AppleActionOnDoubleClick</c> is undocumented:
	/// macOS writes <c>Maximize</c>, <c>Minimize</c>, <c>None</c> and, since macOS 26, <c>Fill</c>; <c>Fill</c> and
	/// <c>Maximize</c> map to zoom. Older systems only write the <c>AppleMiniaturizeOnDoubleClick</c> flag.
	/// </summary>
	internal static DoubleClickAction ResolveDoubleClickAction(NSUserDefaults defaults)
	{
		var action = defaults.StringForKey("AppleActionOnDoubleClick");
		if (string.Equals(action, "Minimize", StringComparison.OrdinalIgnoreCase))
			return DoubleClickAction.Minimize;
		if (string.Equals(action, "None", StringComparison.OrdinalIgnoreCase))
			return DoubleClickAction.None;
		if (!string.IsNullOrEmpty(action))
			return DoubleClickAction.Zoom;
		return defaults.BoolForKey("AppleMiniaturizeOnDoubleClick") ? DoubleClickAction.Minimize : DoubleClickAction.Zoom;
	}

	static void PerformDoubleClickAction(NSWindow window, DoubleClickAction action)
	{
		switch (action)
		{
			case DoubleClickAction.Minimize:
				window.PerformMiniaturize(window);
				break;
			case DoubleClickAction.Zoom:
				window.PerformZoom(window);
				break;
		}
	}
}
