using CoreGraphics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Handlers;
using AppKit;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public partial class RadioButtonHandler : MacOSViewHandler<IRadioButton, NSView>
{
	public static readonly IPropertyMapper<IRadioButton, RadioButtonHandler> Mapper =
		new PropertyMapper<IRadioButton, RadioButtonHandler>(ViewMapper)
		{
			[nameof(IView.IsEnabled)] = MapIsEnabled,
			[nameof(IView.Background)] = MapBackground,
			[nameof(IRadioButton.IsChecked)] = MapIsChecked,
			[nameof(ITextStyle.TextColor)] = MapTextColor,
			[nameof(IText.Text)] = MapContent,
			[nameof(IContentView.Content)] = MapContent,
			[nameof(TemplatedView.ControlTemplate)] = MapControlTemplate,
		};

	bool _updating;
	bool _isTemplated;
	bool _nativeChromeCleared;
	NSButton? _nativeButton;
	NSView? _templatedPlatformView;
	IView? _templatedContentView;

	public RadioButtonHandler() : base(Mapper)
	{
	}

	static bool ShouldUseTemplate(IRadioButton? view) =>
		view is RadioButton rb && (rb.ResolveControlTemplate() != null || rb.Content is View);

	static void EnsureTemplateApplied(IRadioButton? view)
	{
		if (view is RadioButton rb && rb.Content is View && rb.ResolveControlTemplate() == null)
			rb.ControlTemplate = RadioButton.DefaultTemplate;
	}

	protected override NSView CreatePlatformView()
	{
		if (ShouldUseTemplate(VirtualView))
		{
			EnsureTemplateApplied(VirtualView);
			_isTemplated = true;
			return CreateTemplatedContainer();
		}

		_isTemplated = false;
		_nativeButton = CreateNativeRadioButton();
		return _nativeButton;
	}

	MacOSContainerView CreateTemplatedContainer()
	{
		var container = new RadioButtonContainerView
		{
			CrossPlatformMeasure = VirtualViewCrossPlatformMeasure,
			CrossPlatformArrange = VirtualViewCrossPlatformArrange,
			View = VirtualView,
		};
		return container;
	}

	sealed class RadioButtonContainerView : MacOSContainerView
	{
		public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;
	}

	MacOSRadioButton CreateNativeRadioButton()
	{
		var button = new MacOSRadioButton
		{
			Title = string.Empty,
			IsTemplated = () => _isTemplated,
		};
		button.SetButtonType(NSButtonType.Radio);
		return button;
	}

	protected override void ConnectHandler(NSView platformView)
	{
		base.ConnectHandler(platformView);

		if (platformView is MacOSContainerView container)
		{
			container.CrossPlatformMeasure = VirtualViewCrossPlatformMeasure;
			container.CrossPlatformArrange = VirtualViewCrossPlatformArrange;
			container.View = VirtualView;
		}

		if (_nativeButton != null)
			_nativeButton.Activated += OnActivated;
	}

	protected override void DisconnectHandler(NSView platformView)
	{
		if (_nativeButton != null)
			_nativeButton.Activated -= OnActivated;

		if (platformView is MacOSContainerView container)
		{
			container.CrossPlatformMeasure = null;
			container.CrossPlatformArrange = null;
			container.View = null;
		}

		_templatedPlatformView = null;
		_templatedContentView = null;
		base.DisconnectHandler(platformView);
	}

	Graphics.Size VirtualViewCrossPlatformMeasure(double widthConstraint, double heightConstraint)
	{
		if (!_isTemplated && _nativeButton != null)
		{
			var intrinsic = _nativeButton.IntrinsicContentSize;
			if (intrinsic.Width >= 0 && intrinsic.Height >= 0)
				return new Graphics.Size(intrinsic.Width, intrinsic.Height);
			var fitting = _nativeButton.FittingSize;
			return new Graphics.Size(fitting.Width, fitting.Height);
		}

		return VirtualView?.CrossPlatformMeasure(widthConstraint, heightConstraint) ?? Graphics.Size.Zero;
	}

	Graphics.Size VirtualViewCrossPlatformArrange(Graphics.Rect bounds)
	{
		if (!_isTemplated && _nativeButton != null)
		{
			_nativeButton.Frame = new CGRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
			return bounds.Size;
		}

		return VirtualView?.CrossPlatformArrange(bounds) ?? Graphics.Size.Zero;
	}

	public override Graphics.Size GetDesiredSize(double widthConstraint, double heightConstraint)
	{
		if (_isTemplated && VirtualView != null && PlatformView is not MacOSContainerView)
			return VirtualView.CrossPlatformMeasure(widthConstraint, heightConstraint);

		if (!_isTemplated && PlatformView is MacOSContainerView && _nativeButton != null)
		{
			var intrinsic = _nativeButton.IntrinsicContentSize;
			if (intrinsic.Width >= 0 && intrinsic.Height >= 0)
				return new Graphics.Size(intrinsic.Width, intrinsic.Height);
			var fitting = _nativeButton.FittingSize;
			return new Graphics.Size(fitting.Width, fitting.Height);
		}

		return base.GetDesiredSize(widthConstraint, heightConstraint);
	}

	public override void PlatformArrange(Graphics.Rect rect)
	{
		base.PlatformArrange(rect);

		if (_isTemplated)
		{
			VirtualView?.CrossPlatformArrange(new Graphics.Rect(0, 0, rect.Width, rect.Height));
		}
		else if (PlatformView is MacOSContainerView && _nativeButton != null)
		{
			_nativeButton.Frame = new CGRect(0, 0, rect.Width, rect.Height);
		}
	}

	void OnActivated(object? sender, EventArgs e)
	{
		if (_updating || VirtualView == null || _nativeButton == null)
			return;

		_updating = true;
		try
		{
			if (_isTemplated)
			{
				if (VirtualView is not VisualElement ve || ve.IsEnabled)
					VirtualView.IsChecked = true;
				_nativeButton.State = VirtualView.IsChecked ? NSCellStateValue.On : NSCellStateValue.Off;
			}
			else
			{
				VirtualView.IsChecked = _nativeButton.State == NSCellStateValue.On;
			}
		}
		finally
		{
			_updating = false;
		}
	}

	public static new void MapIsEnabled(IViewHandler handler, IView view)
	{
		if (handler is RadioButtonHandler { _isTemplated: false, _nativeButton: { } btn })
			btn.Enabled = view.IsEnabled;
		else
			MacOSViewHandler<IRadioButton, NSView>.MapIsEnabled(handler, view);
	}

	public static new void MapBackground(IViewHandler handler, IView view)
	{
		if (handler is RadioButtonHandler { _isTemplated: true })
		{
			if (handler.PlatformView is NSView pv && pv.Layer != null)
				pv.Layer.BackgroundColor = null;
			return;
		}

		MacOSViewHandler<IRadioButton, NSView>.MapBackground(handler, view);
	}

	public static void MapIsChecked(RadioButtonHandler handler, IRadioButton view)
	{
		if (handler._updating)
			return;

		if (handler._nativeButton != null)
			handler._nativeButton.State = view.IsChecked ? NSCellStateValue.On : NSCellStateValue.Off;
	}

	public static void MapTextColor(RadioButtonHandler handler, IRadioButton view)
	{
		if (!handler._isTemplated && handler._nativeButton != null &&
			view is ITextStyle textStyle && textStyle.TextColor != null)
		{
			handler._nativeButton.ContentTintColor = textStyle.TextColor.ToPlatformColor();
		}
	}

	public static void MapControlTemplate(RadioButtonHandler handler, IRadioButton view)
		=> handler.UpdateContent();

	public static void MapContent(RadioButtonHandler handler, IRadioButton view)
		=> handler.UpdateContent();

	void UpdateContent()
	{
		if (PlatformView == null || VirtualView == null)
			return;

		var shouldBeTemplated = ShouldUseTemplate(VirtualView);
		if (shouldBeTemplated)
			EnsureTemplateApplied(VirtualView);

		_isTemplated = shouldBeTemplated;

		if (_isTemplated)
		{
			if (PlatformView is MacOSRadioButton btn && !_nativeChromeCleared)
			{
				_nativeChromeCleared = true;
				btn.Title = string.Empty;
				btn.Bordered = false;
				btn.Transparent = true;
				btn.ImagePosition = NSCellImagePosition.NoImage;
			}

			var presented = VirtualView.PresentedContent;
			if (!ReferenceEquals(presented, _templatedContentView) || _templatedPlatformView?.Superview != PlatformView)
			{
				foreach (var subview in PlatformView.Subviews)
					subview.RemoveFromSuperview();

				_templatedContentView = null;
				_templatedPlatformView = null;

				if (presented is IView contentView && MauiContext != null)
				{
					_templatedContentView = contentView;
					_templatedPlatformView = contentView.ToMacOSPlatform(MauiContext);
					PlatformView.AddSubview(_templatedPlatformView);
				}
			}

			MapBackground(this, VirtualView);
			PlatformView.InvalidateIntrinsicContentSize();
			PlatformView.NeedsLayout = true;
			VirtualView.InvalidateMeasure();
			return;
		}

		// Native untemplated NSButton radio
		if (_templatedPlatformView != null)
		{
			_templatedPlatformView.RemoveFromSuperview();
			_templatedPlatformView = null;
			_templatedContentView = null;
		}

		if (PlatformView is MacOSContainerView container)
		{
			if (_nativeButton == null)
			{
				_nativeButton = CreateNativeRadioButton();
				_nativeButton.Activated += OnActivated;
			}

			if (_nativeButton.Superview != container)
			{
				foreach (var subview in container.Subviews)
					subview.RemoveFromSuperview();
				container.AddSubview(_nativeButton);
			}

			container.InterceptChildHitTesting = false;
		}
		else if (PlatformView is MacOSRadioButton btn && _nativeChromeCleared)
		{
			_nativeChromeCleared = false;
			btn.SetButtonType(NSButtonType.Radio);
			btn.Transparent = false;
			btn.ImagePosition = NSCellImagePosition.ImageLeft;
		}

		ApplyNativeContent(VirtualView);
		MapIsChecked(this, VirtualView);
		MapTextColor(this, VirtualView);
		MapIsEnabled(this, VirtualView);
		MapBackground(this, VirtualView);
		PlatformView.InvalidateIntrinsicContentSize();
		PlatformView.NeedsLayout = true;
		VirtualView.InvalidateMeasure();
	}

	void ApplyNativeContent(IRadioButton view)
	{
		if (_nativeButton == null)
			return;

		var text = ExtractContentText(view) ?? string.Empty;

		// Apply TextTransform if available
		if (view is Microsoft.Maui.Controls.RadioButton rb)
		{
			text = rb.TextTransform switch
			{
				TextTransform.Uppercase => text.ToUpperInvariant(),
				TextTransform.Lowercase => text.ToLowerInvariant(),
				_ => text,
			};
		}

		_nativeButton.Title = text;
		_nativeButton.InvalidateIntrinsicContentSize();
	}

	static string? ExtractContentText(IRadioButton view)
	{
		var content = view.Content;
		if (content == null)
			return null;

		if (content is string s)
			return s;

		// For View content, try to extract meaningful text
		if (content is IText textView && !string.IsNullOrEmpty(textView.Text))
			return textView.Text;

		if (content is ILabel label && !string.IsNullOrEmpty(label.Text))
			return label.Text;

		// Recursively search child views for text content
		if (content is IView viewContent)
		{
			var extracted = ExtractTextFromViewTree(viewContent);
			if (!string.IsNullOrEmpty(extracted))
				return extracted;
		}

		return content.ToString();
	}

	static string? ExtractTextFromViewTree(IView view)
	{
		if (view is IText tv && !string.IsNullOrEmpty(tv.Text))
			return tv.Text;
		if (view is ILabel lbl && !string.IsNullOrEmpty(lbl.Text))
			return lbl.Text;

		if (view is Microsoft.Maui.ILayout layout)
		{
			foreach (var child in layout)
			{
				var text = ExtractTextFromViewTree(child);
				if (!string.IsNullOrEmpty(text))
					return text;
			}
		}

		return null;
	}

	sealed class MacOSRadioButton : NSButton
	{
		public Func<bool>? IsTemplated { get; set; }

		public override NSView? HitTest(CGPoint point) =>
			IsTemplated?.Invoke() == true ? (Frame.Contains(point) ? this : null) : base.HitTest(point);
	}
}
