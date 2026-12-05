using CoreGraphics;
using Foundation;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Handlers;
using AppKit;

using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

public partial class RadioButtonHandler : MacOSViewHandler<IRadioButton, NSButton>
{
	public static readonly IPropertyMapper<IRadioButton, RadioButtonHandler> Mapper =
		new PropertyMapper<IRadioButton, RadioButtonHandler>(ViewMapper)
		{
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
	bool _defaultBordered;
	NSCellImagePosition _defaultImagePosition;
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

	protected override NSButton CreatePlatformView()
	{
		var button = new MacOSRadioButton
		{
			Title = string.Empty,
			IsTemplated = () => _isTemplated,
		};
		button.SetButtonType(NSButtonType.Radio);
		_defaultBordered = button.Bordered;
		_defaultImagePosition = button.ImagePosition;

		if (ShouldUseTemplate(VirtualView))
		{
			EnsureTemplateApplied(VirtualView);
			_isTemplated = true;
			ConfigureTemplatedChrome(button);
		}
		else
		{
			_isTemplated = false;
		}

		return button;
	}

	void ConfigureTemplatedChrome(NSButton button)
	{
		_nativeChromeCleared = true;
		button.Title = string.Empty;
		button.Bordered = false;
		button.Transparent = true;
		button.ImagePosition = NSCellImagePosition.NoImage;
	}

	void RestoreNativeChrome(NSButton button)
	{
		_nativeChromeCleared = false;
		button.SetButtonType(NSButtonType.Radio);
		button.Bordered = _defaultBordered;
		button.Transparent = false;
		button.ImagePosition = _defaultImagePosition;
	}

	protected override void ConnectHandler(NSButton platformView)
	{
		base.ConnectHandler(platformView);
		platformView.Activated += OnActivated;
	}

	protected override void DisconnectHandler(NSButton platformView)
	{
		platformView.Activated -= OnActivated;
		_templatedPlatformView?.RemoveFromSuperview();
		_templatedPlatformView = null;
		_templatedContentView = null;
		base.DisconnectHandler(platformView);
	}

	public override Graphics.Size GetDesiredSize(double widthConstraint, double heightConstraint) =>
		_isTemplated && VirtualView != null
			? VirtualView.CrossPlatformMeasure(widthConstraint, heightConstraint)
			: base.GetDesiredSize(widthConstraint, heightConstraint);

	public override void PlatformArrange(Graphics.Rect rect)
	{
		base.PlatformArrange(rect);

		if (_isTemplated)
			VirtualView?.CrossPlatformArrange(new Graphics.Rect(0, 0, rect.Width, rect.Height));
	}

	void OnActivated(object? sender, EventArgs e)
	{
		if (_updating || VirtualView == null)
			return;

		_updating = true;
		try
		{
			if (_isTemplated)
			{
				if (VirtualView is not VisualElement ve || ve.IsEnabled)
					VirtualView.IsChecked = true;
				PlatformView.State = VirtualView.IsChecked ? NSCellStateValue.On : NSCellStateValue.Off;
			}
			else
			{
				VirtualView.IsChecked = PlatformView.State == NSCellStateValue.On;
			}
		}
		finally
		{
			_updating = false;
		}
	}

	public static new void MapBackground(IViewHandler handler, IView view)
	{
		if (handler is RadioButtonHandler { _isTemplated: true })
		{
			if (handler.PlatformView is NSView pv && pv.Layer != null)
				pv.Layer.BackgroundColor = null;
			return;
		}

		MacOSViewHandler<IRadioButton, NSButton>.MapBackground(handler, view);
	}

	public static void MapIsChecked(RadioButtonHandler handler, IRadioButton view)
	{
		if (handler._updating || handler.PlatformView == null)
			return;

		// Keep NSButton.State in sync in both native and templated modes so AccessibilityValue stays accurate.
		handler.PlatformView.State = view.IsChecked ? NSCellStateValue.On : NSCellStateValue.Off;
	}

	public static void MapTextColor(RadioButtonHandler handler, IRadioButton view)
	{
		if (!handler._isTemplated && handler.PlatformView != null &&
			view is ITextStyle textStyle && textStyle.TextColor != null)
		{
			handler.PlatformView.ContentTintColor = textStyle.TextColor.ToPlatformColor();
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
			if (!_nativeChromeCleared)
				ConfigureTemplatedChrome(PlatformView);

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

			MapIsChecked(this, VirtualView);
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

		if (_nativeChromeCleared)
			RestoreNativeChrome(PlatformView);

		ApplyNativeContent(VirtualView);
		MapIsChecked(this, VirtualView);
		MapTextColor(this, VirtualView);
		MapBackground(this, VirtualView);
		PlatformView.InvalidateIntrinsicContentSize();
		PlatformView.NeedsLayout = true;
		VirtualView.InvalidateMeasure();
	}

	void ApplyNativeContent(IRadioButton view)
	{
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

		PlatformView.Title = text;
		PlatformView.InvalidateIntrinsicContentSize();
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

		public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

		public override NSView? HitTest(CGPoint point) =>
			IsTemplated?.Invoke() == true ? (Frame.Contains(point) ? this : null) : base.HitTest(point);

		public override string? AccessibilityRole =>
			IsTemplated?.Invoke() == true ? NSAccessibilityRoles.RadioButtonRole : base.AccessibilityRole;

		public override NSObject? AccessibilityValue
		{
			get => IsTemplated?.Invoke() == true
				? NSNumber.FromInt32(State == NSCellStateValue.On ? 1 : 0)
				: base.AccessibilityValue;
			set => base.AccessibilityValue = value;
		}

		public override bool AccessibilityPerformPress()
		{
			if (IsTemplated?.Invoke() == true)
			{
				if (!Enabled)
					return false;

				PerformClick(this);
				return true;
			}

			return base.AccessibilityPerformPress();
		}
	}
}
