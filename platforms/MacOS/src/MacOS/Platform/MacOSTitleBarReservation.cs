using System.Runtime.CompilerServices;
using AppKit;
using CoreGraphics;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

/// <summary>
/// The strip a visible window TitleBar reserves at the top of the window. The window handler publishes the
/// TitleBar's bottom edge in window coordinates; each container converts it and reserves only the part that overlaps
/// its own bounds, so a container below the native chrome, or a detail column, reserves the right amount.
/// Without a visible TitleBar the reservation is 0 and every consumer keeps its previous rectangle.
/// </summary>
internal static class MacOSTitleBarReservation
{
	static readonly ConditionalWeakTable<NSWindow, MacOSTitleBarController> Controllers = new();
	static int _controllerCount;

	internal static bool HasControllers => Volatile.Read(ref _controllerCount) > 0;

	/// <summary>
	/// Raised on the main thread after the TitleBar reservation of a window that has had a TitleBar changed, or its
	/// native chrome did.
	/// </summary>
	internal static event Action<NSWindow>? Changed;

	internal static void RaiseChanged(NSWindow window) => Changed?.Invoke(window);

	internal static void Register(NSWindow window, MacOSTitleBarController controller)
	{
		Controllers.AddOrUpdate(window, controller);
		Interlocked.Increment(ref _controllerCount);
	}

	internal static void Unregister(NSWindow window, MacOSTitleBarController controller)
	{
		if (Controllers.TryGetValue(window, out var current) && current == controller)
			Controllers.Remove(window);
		Interlocked.Decrement(ref _controllerCount);
	}

	internal static MacOSTitleBarController? GetController(NSWindow? window) =>
		window != null && HasControllers && Controllers.TryGetValue(window, out var controller) ? controller : null;

	/// <summary>Whether <paramref name="window"/> shows a TitleBar, inline or stacked.</summary>
	internal static bool IsTitleBarVisible(NSWindow? window) => GetController(window)?.IsVisible == true;

	/// <summary>The TitleBar's bottom edge in window coordinates, or null when no TitleBar is visible.</summary>
	internal static nfloat? GetEdgeInWindow(NSWindow? window) => GetController(window)?.ReservationEdge;

	/// <summary>The height at the top of <paramref name="container"/> that the TitleBar overlaps.</summary>
	internal static nfloat GetTopInset(NSView container)
	{
		if (GetEdgeInWindow(container.Window) is not { } edge)
			return 0;

		var bounds = container.Bounds;
		var point = container.ConvertPointFromView(new CGPoint(0, edge), null);
		var reserve = container.IsFlipped ? point.Y - bounds.Y : bounds.GetMaxY() - point.Y;
		return (nfloat)Math.Clamp((double)reserve, 0, Math.Max(0, (double)bounds.Height));
	}

	/// <summary><paramref name="container"/>'s bounds without the strip the TitleBar overlaps.</summary>
	internal static CGRect GetAvailableBounds(NSView container)
	{
		var bounds = container.Bounds;
		var reserve = GetTopInset(container);
		if (reserve <= 0)
			return bounds;

		return container.IsFlipped
			? new CGRect(bounds.X, bounds.Y + reserve, bounds.Width, bounds.Height - reserve)
			: new CGRect(bounds.X, bounds.Y, bounds.Width, bounds.Height - reserve);
	}

	/// <summary>Whether <paramref name="view"/> is part of a TitleBar's content.</summary>
	internal static bool IsInsideTitleBar(NSView view)
	{
		if (!HasControllers)
			return false;

		for (var current = view.Superview; current != null; current = current.Superview)
		{
			if (current is MacOSTitleBarHost)
				return true;
		}
		return false;
	}
}
