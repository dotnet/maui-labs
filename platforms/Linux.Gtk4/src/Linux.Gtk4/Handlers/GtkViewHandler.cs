using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

/// <summary>
/// Base handler for all GTK-backed MAUI views.
/// Bridges MAUI's layout coordinates to GTK widget allocation.
/// </summary>
public abstract class GtkViewHandler<TVirtualView, TPlatformView> : ViewHandler<TVirtualView, TPlatformView>
	where TVirtualView : class, IView
	where TPlatformView : Gtk.Widget
{
	readonly GtkCssStyles _cssStyles = new();
	readonly Dictionary<nint, (Gtk.StyleContext Context, Gtk.CssProvider Provider)> _cssProviders = new();

	public static new IPropertyMapper<IView, GtkViewHandler<TVirtualView, TPlatformView>> ViewMapper =
		new PropertyMapper<IView, GtkViewHandler<TVirtualView, TPlatformView>>(ViewHandler.ViewMapper)
		{
			[nameof(IView.Background)] = MapBackground,
			[nameof(IView.Opacity)] = MapOpacity,
			[nameof(IView.Visibility)] = MapVisibility,
			[nameof(IView.IsEnabled)] = MapIsEnabled,
			[nameof(IView.Semantics)] = MapSemantics,
			[nameof(IView.AutomationId)] = MapAutomationId,
			[nameof(IView.Shadow)] = MapShadow,
			[nameof(IView.InputTransparent)] = MapInputTransparent,
			[nameof(IView.Clip)] = MapClip,
			[nameof(IView.FlowDirection)] = MapFlowDirection,
			[nameof(IView.ZIndex)] = MapZIndex,
			// Transforms — needed for animations (TranslateTo, ScaleTo, RotateTo)
			[nameof(IView.TranslationX)] = MapTransformProperty,
			[nameof(IView.TranslationY)] = MapTransformProperty,
			[nameof(IView.Scale)] = MapTransformProperty,
			[nameof(IView.ScaleX)] = MapTransformProperty,
			[nameof(IView.ScaleY)] = MapTransformProperty,
			[nameof(IView.Rotation)] = MapTransformProperty,
			[nameof(IView.RotationX)] = MapTransformProperty,
			[nameof(IView.RotationY)] = MapTransformProperty,
			[nameof(IView.AnchorX)] = MapTransformProperty,
			[nameof(IView.AnchorY)] = MapTransformProperty,
			// ToolTip
			["ToolTipProperties.Text"] = MapToolTip,
			// ContextFlyout
			["ContextFlyout"] = MapContextFlyout,
		};

	public static new CommandMapper<TVirtualView, GtkViewHandler<TVirtualView, TPlatformView>> ViewCommandMapper =
		new(ViewHandler.ViewCommandMapper)
		{
			["Focus"] = MapFocus,
			["Unfocus"] = MapUnfocus,
			[nameof(IView.InvalidateMeasure)] = (handler, view, args) =>
			{
				if (handler.PlatformView is { } widget)
					GtkLayoutPanel.InvalidateLayout(widget);
				handler.InvalidateNativeAllocation();
			},
		};

	protected GtkViewHandler(IPropertyMapper mapper, CommandMapper? commandMapper = null)
		: base(MauiMapperBridge<TVirtualView>.Properties(mapper),
			MauiMapperBridge<TVirtualView>.Commands(commandMapper ?? ViewCommandMapper))
	{
	}

	Gtk.EventControllerMotion? _vsmMotion;
	Gtk.GestureClick? _vsmClick;
	Gtk.EventControllerFocus? _vsmFocus;
	static readonly PropertyInfo? s_isItemSelected = typeof(Microsoft.Maui.Controls.VisualElement)
		.GetProperty("IsItemSelected", BindingFlags.Instance | BindingFlags.NonPublic);
	bool _isPointerOver;
	Rect _lastArrangeRect;

	Gtk.CssProvider? _transitionCssProvider;
	Platform.GtkAllocationObserver? _pageAllocationObserver;
	protected int LayoutGeneration { get; private set; }

	protected void InvalidateNativeAllocation() => _pageAllocationObserver?.Invalidate();

	public override void SetVirtualView(IView view)
	{
		var changed = ((IElementHandler)this).VirtualView != view;
		if (changed)
			LayoutGeneration++;
		base.SetVirtualView(view);
		if (changed)
			_pageAllocationObserver?.Invalidate();
	}

	protected override void ConnectHandler(TPlatformView platformView)
	{
		base.ConnectHandler(platformView);
		LayoutGeneration++;
		SetupVisualStateTracking(platformView);
		ApplyTransitionCss(platformView);
		if (VirtualView is Microsoft.Maui.Controls.Page)
		{
			_pageAllocationObserver = new Platform.GtkAllocationObserver(platformView, (width, height) =>
			{
				var view = VirtualView;
				var generation = LayoutGeneration;
				if (view == null || platformView.GetParent() is Platform.GtkLayoutPanel)
					return;
				view.Measure(width, height);
				if (LayoutGeneration == generation && VirtualView == view && PlatformView == platformView)
					view.Arrange(new Rect(0, 0, width, height));
			}, MauiContext?.Services.GetService(typeof(Microsoft.Extensions.Logging.ILoggerFactory)) is
				Microsoft.Extensions.Logging.ILoggerFactory factory ? factory.CreateLogger(GetType().FullName!) : null);
		}
	}

	protected override void DisconnectHandler(TPlatformView platformView)
	{
		LayoutGeneration++;
		_pageAllocationObserver?.Dispose();
		_pageAllocationObserver = null;
		_zIndexMap.TryRemove(platformView.Handle.DangerousGetHandle(), out _);
		_contextFlyout?.Dispose();
		_contextFlyout = null;
		CleanupVisualStateTracking(platformView);
		RemoveTransitionCss(platformView);
		foreach (var (context, provider) in _cssProviders.Values)
		{
			context.RemoveProvider(provider);
			provider.Dispose();
		}
		_cssProviders.Clear();
		_cssStyles.Clear();
		base.DisconnectHandler(platformView);
	}

	void SetupVisualStateTracking(Gtk.Widget widget)
	{
		_vsmMotion = Gtk.EventControllerMotion.New();
		_vsmMotion.OnEnter += OnPointerEnter;
		_vsmMotion.OnLeave += OnPointerLeave;
		widget.AddController(_vsmMotion);

		_vsmClick = Gtk.GestureClick.New();
		_vsmClick.OnPressed += OnPressed;
		_vsmClick.OnReleased += OnReleased;
		widget.AddController(_vsmClick);

		_vsmFocus = Gtk.EventControllerFocus.New();
		_vsmFocus.OnEnter += OnFocusIn;
		_vsmFocus.OnLeave += OnFocusOut;
		widget.AddController(_vsmFocus);
	}

	void CleanupVisualStateTracking(Gtk.Widget widget)
	{
		// Removing a controller releases GTK's reference, not its managed signal
		// closures. Disconnect while the controller is still owned by the handler.
		if (_vsmMotion != null)
		{
			_vsmMotion.OnEnter -= OnPointerEnter;
			_vsmMotion.OnLeave -= OnPointerLeave;
			widget.RemoveController(_vsmMotion);
			_vsmMotion = null;
		}
		if (_vsmClick != null)
		{
			_vsmClick.OnPressed -= OnPressed;
			_vsmClick.OnReleased -= OnReleased;
			widget.RemoveController(_vsmClick);
			_vsmClick = null;
		}
		if (_vsmFocus != null)
		{
			_vsmFocus.OnEnter -= OnFocusIn;
			_vsmFocus.OnLeave -= OnFocusOut;
			widget.RemoveController(_vsmFocus);
			_vsmFocus = null;
		}
		_isPointerOver = false;
	}

	void OnPointerEnter(Gtk.EventControllerMotion sender, Gtk.EventControllerMotion.EnterSignalArgs args)
	{
		_isPointerOver = true;
		if (VirtualView is Microsoft.Maui.Controls.VisualElement ve)
			Microsoft.Maui.Controls.VisualStateManager.GoToState(ve, "PointerOver");
	}

	void OnPointerLeave(Gtk.EventControllerMotion sender, EventArgs args)
	{
		_isPointerOver = false;
		GoToCurrentState();
	}

	void OnPressed(Gtk.GestureClick sender, Gtk.GestureClick.PressedSignalArgs args)
	{
		if (VirtualView is Microsoft.Maui.Controls.VisualElement ve)
			Microsoft.Maui.Controls.VisualStateManager.GoToState(ve, "Pressed");
	}

	void OnReleased(Gtk.GestureClick sender, Gtk.GestureClick.ReleasedSignalArgs args)
	{
		GoToCurrentState();
	}

	void OnFocusIn(Gtk.EventControllerFocus sender, EventArgs args)
	{
		if (VirtualView is Microsoft.Maui.Controls.VisualElement ve)
			Microsoft.Maui.Controls.VisualStateManager.GoToState(ve, "Focused");
	}

	void OnFocusOut(Gtk.EventControllerFocus sender, EventArgs args)
	{
		GoToCurrentState();
	}

	void GoToCurrentState()
	{
		if (VirtualView is not Microsoft.Maui.Controls.VisualElement ve)
			return;

		if (!ve.IsEnabled)
			Microsoft.Maui.Controls.VisualStateManager.GoToState(ve, "Disabled");
		else if (s_isItemSelected?.GetValue(ve) is true || IsNet10SelectedIndicator(ve))
			Microsoft.Maui.Controls.VisualStateManager.GoToState(ve, "Selected");
		else if (_isPointerOver)
			Microsoft.Maui.Controls.VisualStateManager.GoToState(ve, "PointerOver");
		else
			Microsoft.Maui.Controls.VisualStateManager.GoToState(ve, "Normal");
	}

	static bool IsNet10SelectedIndicator(Microsoft.Maui.Controls.VisualElement view)
	{
		if (s_isItemSelected != null ||
			view.Parent is not Microsoft.Maui.Controls.Layout layout ||
			layout.Parent is not Microsoft.Maui.Controls.IndicatorView indicator ||
			!ReferenceEquals(indicator.IndicatorLayout, layout))
			return false;

		// MAUI 10 applies Selected directly to indicator children; unlike MAUI 11 it
		// does not expose IsItemSelected for the GTK event handlers to preserve it.
		var index = layout.Children.IndexOf(view);
		return index >= 0 && index == Math.Min(indicator.Position, indicator.MaximumVisible - 1);
	}

	static void MapFocus(GtkViewHandler<TVirtualView, TPlatformView> handler, TVirtualView view, object? args)
	{
		if (args is RetrievePlatformValueRequest<bool> request)
		{
			try
			{
				var result = handler.PlatformView?.GrabFocus() ?? false;
				request.SetResult(result);
			}
			catch
			{
				request.SetResult(false);
			}
		}
	}

	static void MapUnfocus(GtkViewHandler<TVirtualView, TPlatformView> handler, TVirtualView view, object? args)
	{
		// GTK4 doesn't have a direct "unfocus" — focus the window root instead
		try
		{
			var root = handler.PlatformView?.GetRoot();
			if (root is Gtk.Window window)
				window.GrabFocus();
		}
		catch { }
	}

	/// <summary>
	/// Applies CSS transitions for smooth property changes (background-color, opacity, box-shadow).
	/// This enables VSM state transitions and property animations to animate smoothly.
	/// </summary>
	void ApplyTransitionCss(Gtk.Widget widget)
	{
		_transitionCssProvider = Gtk.CssProvider.New();
		_transitionCssProvider.LoadFromString("* { transition: background-color 200ms ease, opacity 200ms ease, box-shadow 200ms ease, border-radius 200ms ease, color 200ms ease; }");
		widget.GetStyleContext().AddProvider(_transitionCssProvider, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION - 1);
	}

	void RemoveTransitionCss(Gtk.Widget widget)
	{
		if (_transitionCssProvider != null)
		{
			widget.GetStyleContext().RemoveProvider(_transitionCssProvider);
			_transitionCssProvider = null;
		}
	}

	public override void PlatformArrange(Rect rect)
	{
		var platformView = PlatformView;
		if (platformView == null)
			return;

		_lastArrangeRect = rect;

		// Position the widget inside its parent GtkLayoutPanel
		if (platformView.GetParent() is Platform.GtkLayoutPanel layoutPanel)
		{
			// Check if visual transforms are needed
			bool hasTransform = VirtualView != null && (
				VirtualView.Rotation != 0 ||
				VirtualView.TranslationX != 0 || VirtualView.TranslationY != 0 ||
				VirtualView.Scale != 1 || VirtualView.ScaleX != 1 || VirtualView.ScaleY != 1);

			if (hasTransform)
			{
				// When using SetChildTransform, the transform includes the position.
				layoutPanel.SetChildBounds(platformView, 0, 0, (int)rect.Width, (int)rect.Height);
				ApplyTransform(platformView, layoutPanel, rect);
			}
			else
			{
				layoutPanel.SetChildTransform(platformView, null);
				layoutPanel.SetChildBounds(platformView, rect.X, rect.Y, (int)rect.Width, (int)rect.Height);
			}
		}
		else if (VirtualView is not Microsoft.Maui.Controls.Page &&
			VirtualView?.Parent is not Microsoft.Maui.Controls.ContentPage)
		{
			platformView.SetSizeRequest((int)rect.Width, (int)rect.Height);
		}
	}

	void ApplyTransform(Gtk.Widget widget, Platform.GtkLayoutPanel layoutPanel, Rect rect)
	{
		if (VirtualView == null) return;

		var view = VirtualView;
		double sx = view.Scale * view.ScaleX;
		double sy = view.Scale * view.ScaleY;
		bool hasScale = sx != 1.0 || sy != 1.0;
		bool hasRotation = view.Rotation != 0;

		if (!hasScale && !hasRotation)
		{
			// Translation-only: just update position (avoids SetChildTransform issues)
			layoutPanel.SetChildTransform(widget, null);
			layoutPanel.SetChildBounds(widget, rect.X + view.TranslationX, rect.Y + view.TranslationY, (int)rect.Width, (int)rect.Height);
			return;
		}

		var transform = Gsk.Transform.New();

		// Start with the layout position + user translation
		float tx = (float)(rect.X + view.TranslationX);
		float ty = (float)(rect.Y + view.TranslationY);
		if (tx != 0 || ty != 0)
		{
			var pt = Graphene.Point.Alloc();
			pt.Init(tx, ty);
			transform = transform.Translate(pt);
		}

		// Move to anchor, apply rotation/scale, move back
		float anchorX = (float)(view.AnchorX * rect.Width);
		float anchorY = (float)(view.AnchorY * rect.Height);

		var anchorPt = Graphene.Point.Alloc();
		anchorPt.Init(anchorX, anchorY);
		transform = transform!.Translate(anchorPt)!;

		if (hasRotation)
			transform = transform.Rotate((float)view.Rotation)!;

		if (hasScale)
			transform = transform.Scale((float)sx, (float)sy)!;

		var negPt = Graphene.Point.Alloc();
		negPt.Init(-anchorX, -anchorY);
		transform = transform.Translate(negPt)!;

		layoutPanel.SetChildTransform(widget, transform);
	}

	public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
	{
		var platformView = PlatformView;
		if (platformView == null)
			return Size.Zero;

		// Save current size request so we can restore it after measurement.
		// SetSizeRequest(-1,-1) is needed to get the natural size, but leaving
		// it cleared causes GTK to re-allocate at natural width, breaking layout.
		platformView.GetSizeRequest(out var prevW, out var prevH);
		platformView.SetSizeRequest(-1, -1);

		// Measure horizontal natural size
		platformView.MeasureNative(Gtk.Orientation.Horizontal, -1, out var minWidth, out var natWidth, out _, out _);

		var width = Math.Min(natWidth, widthConstraint);

		// If MAUI set an explicit request or maximum, use it
		if (VirtualView is Microsoft.Maui.Controls.VisualElement ve)
		{
			if (ve.WidthRequest >= 0)
				width = Math.Min(ve.WidthRequest, widthConstraint);
			if (ve.MaximumWidthRequest >= 0 && ve.MaximumWidthRequest < width)
				width = ve.MaximumWidthRequest;
		}

		// A wrapping label's rounded natural width can still wrap (for example
		// with letter spacing). Measure its height at MAUI's available width.
		var measureWidth = platformView is Gtk.Label ? widthConstraint : width;
		if (VirtualView is Microsoft.Maui.Controls.VisualElement labelElement && platformView is Gtk.Label)
		{
			if (labelElement.WidthRequest >= 0)
				measureWidth = Math.Min(labelElement.WidthRequest, measureWidth);
			measureWidth = Math.Min(labelElement.MaximumWidthRequest, measureWidth);
		}
		int forWidth = double.IsPositiveInfinity(measureWidth) ? -1 : (int)Math.Clamp(measureWidth, 0, int.MaxValue);
		using var textLayout = (platformView as Gtk.Label)?.GetLayout().Copy();
		var horizontalCssInsets = 0;
		var verticalCssInsets = 0;
		var nativeMinimumHeight = 0;
		if (platformView is Gtk.Label styledLabel)
		{
			var style = styledLabel.GetStyleContext();
			style.GetPadding(out var padding);
			style.GetBorder(out var border);
			horizontalCssInsets = padding.Left + padding.Right + border.Left + border.Right;
			verticalCssInsets = padding.Top + padding.Bottom + border.Top + border.Bottom;
			platformView.MeasureNative(Gtk.Orientation.Vertical, int.MaxValue,
				out nativeMinimumHeight, out _, out _, out _);
		}
		var natHeight = MeasureHeight(forWidth);

		if (platformView is Gtk.Label && width < measureWidth)
		{
			var availableHeight = natHeight;
			var maximumWidth = forWidth < 0 ? int.MaxValue : forWidth;
			var measuredWidth = (int)Math.Clamp(width, 0, maximumWidth);
			var originalWidth = measuredWidth;
			natHeight = MeasureHeight(measuredWidth);

			// Auto columns and non-Fill alignment allocate the reported width.
			// Try the next pixel first; bound larger corrections logarithmically.
			var lowerWidth = measuredWidth;
			long step = 1;
			while (natHeight > availableHeight && measuredWidth < maximumWidth)
			{
				lowerWidth = measuredWidth;
				measuredWidth = (int)Math.Min(measuredWidth + step, maximumWidth);
				natHeight = MeasureHeight(measuredWidth);
				step = Math.Min(step * 2, int.MaxValue);
			}

			var correctedWidth = originalWidth;
			if (natHeight <= availableHeight)
			{
				correctedWidth = measuredWidth;
				while (correctedWidth - lowerWidth > 1)
				{
					measuredWidth = lowerWidth + (correctedWidth - lowerWidth) / 2;
					natHeight = MeasureHeight(measuredWidth);
					if (natHeight > availableHeight)
						lowerWidth = measuredWidth;
					else
						correctedWidth = measuredWidth;
				}
			}

			if (measuredWidth != correctedWidth)
				natHeight = MeasureHeight(correctedWidth);
			width = Math.Max(width, correctedWidth);
		}

		var height = Math.Min(natHeight, heightConstraint);

		if (VirtualView is Microsoft.Maui.Controls.VisualElement ve2)
		{
			if (ve2.HeightRequest >= 0)
				height = Math.Min(ve2.HeightRequest, heightConstraint);
			if (ve2.MaximumHeightRequest >= 0 && ve2.MaximumHeightRequest < height)
				height = ve2.MaximumHeightRequest;
		}

		// Restore previous size request
		platformView.SetSizeRequest(prevW, prevH);

		return new Size(Math.Max(1, width), Math.Max(1, height));

		int MeasureHeight(int availableWidth)
		{
			if (platformView is Gtk.Label nativeLabel && textLayout != null)
			{
				// GTK can cache the old height request after MAUI has arranged the
				// widget. A layout copy measures the text without that request.
				var horizontalInsets = nativeLabel.GetMarginStart() + nativeLabel.GetMarginEnd() +
					horizontalCssInsets;
				int pangoWidth = availableWidth < 0 || (!nativeLabel.GetWrap() && nativeLabel.GetEllipsize() == Pango.EllipsizeMode.None)
					? -1 : (int)Math.Clamp(((long)availableWidth - horizontalInsets) * 1024, 0, int.MaxValue);
				textLayout.SetWidth(pangoWidth);
				textLayout.GetPixelSize(out _, out var textHeight);
				var verticalInsets = nativeLabel.GetMarginTop() + nativeLabel.GetMarginBottom() +
					verticalCssInsets;
				return Math.Max(nativeMinimumHeight, textHeight + verticalInsets);
			}

			platformView.MeasureNative(Gtk.Orientation.Vertical, availableWidth, out _, out var height, out _, out _);
			return height;
		}
	}

	static void MapBackground(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		if (view.Background is SolidPaint solidPaint && solidPaint.Color != null)
		{
			// Clear background-image too — GTK4 themes (e.g. Yaru) use
			// background-image: image(white) on buttons, which overrides background-color.
			handler.UpdateCss(handler.PlatformView,
				$"background-color: {ToGtkColor(solidPaint.Color)}; background-image: none;");
		}
		else if (view.Background is LinearGradientPaint lgp)
		{
			handler.UpdateCss(handler.PlatformView, BuildLinearGradientCss(lgp));
		}
		else if (view.Background is RadialGradientPaint rgp)
		{
			handler.UpdateCss(handler.PlatformView, BuildRadialGradientCss(rgp));
		}
		else
		{
			handler.UpdateCss(handler.PlatformView, null);
		}
	}

	protected static string BuildLinearGradientCss(LinearGradientPaint paint)
	{
		// MAUI uses StartPoint/EndPoint in 0-1 relative coordinates
		var angle = CalculateGradientAngle(paint.StartPoint, paint.EndPoint);
		var stops = string.Join(", ",
			paint.GradientStops
				.OrderBy(s => s.Offset)
				.Select(s => string.Create(CultureInfo.InvariantCulture, $"{ToGtkColor(s.Color)} {s.Offset * 100:F0}%")));
		return string.Create(CultureInfo.InvariantCulture,
			$"background-image: linear-gradient({angle:F0}deg, {stops}); background-color: transparent;");
	}

	static double CalculateGradientAngle(Point start, Point end)
	{
		// CSS gradient angles: 0deg = bottom-to-top, 90deg = left-to-right
		double dx = end.X - start.X;
		double dy = end.Y - start.Y;
		double radians = Math.Atan2(dx, -dy);
		double degrees = radians * 180.0 / Math.PI;
		return (degrees + 360) % 360;
	}

	protected static string BuildRadialGradientCss(RadialGradientPaint paint)
	{
		// MAUI: Center (0-1), Radius (0-1 of element size)
		var cx = paint.Center.X * 100;
		var cy = paint.Center.Y * 100;
		var r = paint.Radius * 100;
		var stops = string.Join(", ",
			paint.GradientStops
				.OrderBy(s => s.Offset)
				.Select(s => string.Create(CultureInfo.InvariantCulture, $"{ToGtkColor(s.Color)} {s.Offset * 100:F0}%")));
		// GTK rejects a percentage size for a circular gradient, so use an ellipse
		// with the same relative radius on both axes.
		return string.Create(CultureInfo.InvariantCulture,
			$"background-image: radial-gradient(ellipse {r:F0}% {r:F0}% at {cx:F0}% {cy:F0}%, {stops}); background-color: transparent;");
	}

	static void MapOpacity(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		if (handler.PlatformView is { } platformView)
			GtkLayoutPanel.SetOpacity(platformView, view.Opacity);
	}

	static void MapVisibility(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		handler.PlatformView?.SetVisible(view.Visibility == Visibility.Visible);
	}

	static void MapIsEnabled(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		handler.PlatformView?.SetSensitive(view.IsEnabled);
		handler.GoToCurrentState();
	}

	/// <summary>
	/// Maps MAUI SemanticProperties to GTK4 accessibility.
	/// GTK4 uses the Gtk.Accessible interface with AT-SPI on Linux.
	/// </summary>
	protected static void MapSemantics(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		var widget = handler.PlatformView;
		if (widget == null)
			return;

		var semantics = view.Semantics;
		if (semantics == null)
		{
			widget.ResetProperty(Gtk.AccessibleProperty.Description);
			if (GtkRuntime.SupportsAccessibleHelpText)
				widget.ResetProperty(Gtk.AccessibleProperty.HelpText);
			widget.SetHeading(false);
			return;
		}

		if (GtkRuntime.SupportsAccessibleHelpText)
		{
			widget.SetAccessibleText(Gtk.AccessibleProperty.Description, semantics.Description);
			widget.SetAccessibleText(Gtk.AccessibleProperty.HelpText, semantics.Hint);
		}
		else
		{
			// GtkAccessibleProperty.HelpText was added in GTK 4.16. Preserve the
			// hint for the supported 4.12/4.14 runtimes without passing enum value
			// 19 to an older GTK, which emits gtk_accessible_attribute_set_remove.
			var description = string.Join(" — ",
				new[] { semantics.Description, semantics.Hint }
					.Where(value => !string.IsNullOrWhiteSpace(value)));
			widget.SetAccessibleText(Gtk.AccessibleProperty.Description, description);
		}
		widget.SetHeading(semantics.HeadingLevel != SemanticHeadingLevel.None);

		var tooltipParts = new List<string>();
		if (!string.IsNullOrEmpty(semantics.Description))
			tooltipParts.Add(semantics.Description);
		if (!string.IsNullOrEmpty(semantics.Hint))
			tooltipParts.Add(semantics.Hint);
		if (tooltipParts.Count > 0)
			widget.SetTooltipText(string.Join(" — ", tooltipParts));
	}

	/// <summary>
	/// Maps MAUI AutomationId to GTK widget name (used by test frameworks like Dogtail).
	/// </summary>
	static void MapAutomationId(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		if (handler.PlatformView != null && view is Microsoft.Maui.Controls.VisualElement ve
			&& !string.IsNullOrEmpty(ve.AutomationId))
		{
			handler.PlatformView.SetName(ve.AutomationId);
		}
	}

	// Preserve the original protected signatures for compiled custom handlers.
	protected void ApplyCss(Gtk.Widget? widget, string css)
		=> UpdateCss(widget, css, nameof(ApplyCss));

	protected void ApplyCssWithSelector(Gtk.Widget? widget, string selector, string css)
		=> UpdateCssWithSelector(widget, selector, css, nameof(ApplyCss));

	/// <summary>
	/// Replaces a mapper's CSS fragment without changing other mappers' styles.
	/// Null or empty CSS removes the fragment. Helpers shared by independent
	/// mappers must pass an explicit property key.
	/// </summary>
	protected void UpdateCss(Gtk.Widget? widget, string? css, [CallerMemberName] string property = "")
		=> UpdateCssWithSelector(widget, "*", css, property);

	protected void UpdateCssWithSelector(Gtk.Widget? widget, string selector, string? css,
		[CallerMemberName] string property = "")
	{
		if (widget == null)
			return;

		var key = widget.Handle.DangerousGetHandle();
		var stylesheet = _cssStyles.Update(key, selector, property, css);
		if (stylesheet.Length == 0)
		{
			if (_cssProviders.Remove(key, out var old))
			{
				old.Context.RemoveProvider(old.Provider);
				old.Provider.Dispose();
			}
			return;
		}

		if (!_cssProviders.TryGetValue(key, out var style))
		{
			style = (widget.GetStyleContext(), Gtk.CssProvider.New());
			style.Provider.LoadFromString(stylesheet);
			style.Context.AddProvider(style.Provider, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION);
			_cssProviders.Add(key, style);
		}
		else
		{
			style.Provider.LoadFromString(stylesheet);
		}
	}

	protected string BuildFontCss(Microsoft.Maui.Font font)
	{
		var fontManager = MauiContext?.Services.GetService(typeof(IGtkFontManager)) as IGtkFontManager;
		return fontManager?.BuildFontCss(font) ?? GtkFontManager.BuildFallbackFontCss(font);
	}

	// GTK CSS needs '.' decimals and an ASCII minus sign, which some cultures don't use.
	internal static string CssPx(double value) => value.ToString(CultureInfo.InvariantCulture) + "px";

	protected static string ToGtkColor(Color color)
	{
		return ToGtkColor(color, color.Alpha);
	}

	internal static string ToGtkColor(Color color, double alpha)
	{
		// GTK CSS needs '.' decimals regardless of the current culture.
		return string.Create(CultureInfo.InvariantCulture,
			$"rgba({(int)(color.Red * 255)},{(int)(color.Green * 255)},{(int)(color.Blue * 255)},{Math.Clamp(alpha, 0, 1):0.###})");
	}

	static void MapShadow(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		var widget = handler.PlatformView;
		if (widget == null) return;

		handler.UpdateCss(widget, BuildShadowCss(view.Shadow));
	}

	internal static string? BuildShadowCss(IShadow? shadow)
	{
		if (shadow == null || shadow.Paint is not SolidPaint paint || paint.Color == null)
			return null;

		// Shadow.Opacity scales the brush's own alpha, as on the other platforms.
		var alpha = paint.Color.Alpha * shadow.Opacity;
		if (alpha <= 0)
			return null;

		// Some cultures format negative numbers with U+2212, which GTK CSS rejects.
		return string.Create(CultureInfo.InvariantCulture,
			$"box-shadow: {shadow.Offset.X:F0}px {shadow.Offset.Y:F0}px {shadow.Radius:F0}px {ToGtkColor(paint.Color, alpha)};");
	}

	static void MapInputTransparent(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		handler.PlatformView?.SetCanTarget(!view.InputTransparent);
	}

	static void MapClip(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		var widget = handler.PlatformView;
		if (widget == null) return;

		var clip = view.Clip;
		if (clip == null)
		{
			widget.SetOverflow(Gtk.Overflow.Visible);
			// Remove only the clip's radius, preserving control and theme styling.
			handler.UpdateCss(widget, null);
			return;
		}

		widget.SetOverflow(Gtk.Overflow.Hidden);

		// Try to extract border-radius from the geometry for common cases
		if (view is Microsoft.Maui.Controls.VisualElement ve && ve.Clip is Microsoft.Maui.Controls.Shapes.RoundRectangleGeometry rrg)
		{
			var cr = rrg.CornerRadius;
			handler.UpdateCss(widget,
				$"border-radius: {(int)cr.TopLeft}px {(int)cr.TopRight}px {(int)cr.BottomRight}px {(int)cr.BottomLeft}px;");
		}
		else if (view is Microsoft.Maui.Controls.VisualElement ve2 && ve2.Clip is Microsoft.Maui.Controls.Shapes.EllipseGeometry)
		{
			handler.UpdateCss(widget, "border-radius: 50%;");
		}
		else
		{
			// For other geometry types, use overflow:hidden which clips to widget bounds
			handler.UpdateCss(widget, "border-radius: 0;");
		}
	}

	static void MapFlowDirection(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		if (handler.PlatformView == null) return;

		var dir = view.FlowDirection switch
		{
			FlowDirection.RightToLeft => Gtk.TextDirection.Rtl,
			FlowDirection.LeftToRight => Gtk.TextDirection.Ltr,
			_ => Gtk.TextDirection.None, // inherit from parent
		};
		handler.PlatformView.SetDirection(dir);
	}

	// Track ZIndex per widget using native handle for uniqueness
	static readonly System.Collections.Concurrent.ConcurrentDictionary<nint, int> _zIndexMap = new();

	static void MapZIndex(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		var widget = handler.PlatformView;
		if (widget == null) return;

		var parent = widget.GetParent();
		if (parent == null) return;

		nint key = widget.Handle.DangerousGetHandle();
		_zIndexMap[key] = view.ZIndex;

		// Reorder siblings: GTK4 draws last child on top.
		// Move widget before the first sibling with higher ZIndex.
		var sibling = parent.GetFirstChild();
		Gtk.Widget? insertBefore = null;

		while (sibling != null)
		{
			if (sibling != widget && _zIndexMap.TryGetValue(sibling.Handle.DangerousGetHandle(), out int sibZ) && sibZ > view.ZIndex)
			{
				insertBefore = sibling;
				break;
			}
			sibling = sibling.GetNextSibling();
		}

		if (insertBefore != null)
			widget.InsertBefore(parent, insertBefore);
		else
			widget.InsertAfter(parent, null); // move to end (highest z)
	}

	/// <summary>
	/// Re-applies Gsk.Transform when animation-driven transform properties change
	/// (TranslationX/Y, Scale, Rotation, etc.).
	/// </summary>
	static void MapTransformProperty(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		var widget = handler.PlatformView;
		if (widget == null) return;

		if (widget.GetParent() is Platform.GtkLayoutPanel layoutPanel)
		{
			var rect = handler._lastArrangeRect;
			if (rect.Width <= 0 || rect.Height <= 0) return;

			bool hasTransform = view.Rotation != 0 ||
				view.TranslationX != 0 || view.TranslationY != 0 ||
				view.Scale != 1 || view.ScaleX != 1 || view.ScaleY != 1;

			if (hasTransform)
			{
				layoutPanel.SetChildBounds(widget, 0, 0, (int)rect.Width, (int)rect.Height);
				handler.ApplyTransform(widget, layoutPanel, rect);
			}
			else
			{
				layoutPanel.SetChildTransform(widget, null);
				layoutPanel.SetChildBounds(widget, rect.X, rect.Y, (int)rect.Width, (int)rect.Height);
			}
		}
	}

	/// <summary>
	/// Maps ToolTipProperties.Text to Gtk.Widget.SetTooltipText().
	/// </summary>
	static void MapToolTip(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		var widget = handler.PlatformView;
		if (widget == null) return;

		string? tooltipText = null;
		if (view is Microsoft.Maui.Controls.BindableObject bo)
			tooltipText = Microsoft.Maui.Controls.ToolTipProperties.GetText(bo)?.ToString();

		widget.SetTooltipText(string.IsNullOrEmpty(tooltipText) ? null : tooltipText);
	}

	GtkContextFlyout? _contextFlyout;

	/// <summary>
	/// Maps FlyoutBase.ContextFlyout to a GTK4 right-click popup menu.
	/// </summary>
	static void MapContextFlyout(GtkViewHandler<TVirtualView, TPlatformView> handler, IView view)
	{
		handler._contextFlyout?.Dispose();
		handler._contextFlyout = handler.PlatformView is { } widget &&
			view is Microsoft.Maui.Controls.BindableObject bindable &&
			Microsoft.Maui.Controls.FlyoutBase.GetContextFlyout(bindable) is Microsoft.Maui.Controls.MenuFlyout menu
				? new GtkContextFlyout(widget, menu, handler.MauiContext?.Services.GetService(typeof(IGtkFontManager)) as IGtkFontManager)
				: null;
	}
}

// Convenience overload for measuring GTK widgets
internal static class GtkWidgetMeasureExtensions
{
	public static void Measure(this Gtk.Widget widget, out int minWidth, out int natWidth, out int minHeight, out int natHeight)
	{
		widget.MeasureNative(Gtk.Orientation.Horizontal, -1, out minWidth, out natWidth, out _, out _);
		widget.MeasureNative(Gtk.Orientation.Vertical, -1, out minHeight, out natHeight, out _, out _);
	}

	public static void MeasureNative(this Gtk.Widget widget, Gtk.Orientation orientation, int forSize,
		out int minimum, out int natural, out int minimumBaseline, out int naturalBaseline)
	{
		widget.Measure(orientation, forSize, out minimum, out natural, out minimumBaseline, out naturalBaseline);
	}
}
