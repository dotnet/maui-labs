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

	static readonly NSString ValueChangedNotificationName = new("AXValueChanged");

	// Applied when Content is a View and no template resolves. A private wrapper around
	// RadioButton.DefaultTemplate, so it can't be confused with a template the app assigned.
	static readonly ControlTemplate s_injectedDefaultTemplate = new(() => RadioButton.DefaultTemplate.CreateContent());

	bool _updating;
	bool _adjustingTemplate;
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
			rb.ControlTemplate = s_injectedDefaultTemplate;
	}

	// Undo EnsureTemplateApplied once Content is no longer a View, so text content returns to the
	// native NSButton radio. Explicit or style-provided templates are never cleared.
	static void ReleaseInjectedTemplate(IRadioButton? view)
	{
		if (view is RadioButton rb && rb.Content is not View && ReferenceEquals(rb.ControlTemplate, s_injectedDefaultTemplate))
			rb.ClearValue(TemplatedView.ControlTemplateProperty);
	}

	protected override NSButton CreatePlatformView()
	{
		var button = new MacOSRadioButton
		{
			Title = string.Empty,
			IsTemplated = () => _isTemplated,
			IsCheckedValue = () => ((IElementHandler)this).VirtualView is IRadioButton rb && rb.IsChecked,
			SyncState = () =>
			{
				if (((IElementHandler)this).VirtualView is IRadioButton rb && ((IElementHandler)this).PlatformView is NSButton btn)
					btn.State = rb.IsChecked ? NSCellStateValue.On : NSCellStateValue.Off;
			},
		};
		button.SetButtonType(NSButtonType.Radio);
		_defaultBordered = button.Bordered;
		_defaultImagePosition = button.ImagePosition;

		var virtualView = ((IElementHandler)this).VirtualView as IRadioButton;
		ReleaseInjectedTemplate(virtualView);
		if (ShouldUseTemplate(virtualView))
		{
			EnsureTemplateApplied(virtualView);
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
		// Avoid NSButtonType.Radio in templated mode so AppKit does not auto-group across MAUI GroupNames.
		button.SetButtonType(NSButtonType.PushOnPushOff);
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
		ReleaseTemplatedContent();
		base.DisconnectHandler(platformView);
	}

	void ReleaseTemplatedContent()
	{
		_templatedPlatformView?.RemoveFromSuperview();
		var content = _templatedContentView;
		_templatedPlatformView = null;
		_templatedContentView = null;
		// The discarded template tree gets new handlers if it is shown again, so release all of them.
		content?.DisconnectHandlers();
	}

	public override Graphics.Size GetDesiredSize(double widthConstraint, double heightConstraint) =>
		_isTemplated && ((IElementHandler)this).VirtualView is IRadioButton view
			? view.CrossPlatformMeasure(widthConstraint, heightConstraint)
			: base.GetDesiredSize(widthConstraint, heightConstraint);

	public override void PlatformArrange(Graphics.Rect rect)
	{
		base.PlatformArrange(rect);

		if (_isTemplated && ((IElementHandler)this).VirtualView is IRadioButton view)
			view.CrossPlatformArrange(new Graphics.Rect(0, 0, rect.Width, rect.Height));
	}

	void OnActivated(object? sender, EventArgs e)
	{
		if (_updating ||
			((IElementHandler)this).VirtualView is not IRadioButton virtualView ||
			((IElementHandler)this).PlatformView is not NSButton platformView)
		{
			return;
		}

		_updating = true;
		try
		{
			if (_isTemplated)
			{
				if (virtualView is not VisualElement ve || ve.IsEnabled)
					virtualView.IsChecked = true;
				platformView.State = virtualView.IsChecked ? NSCellStateValue.On : NSCellStateValue.Off;
			}
			else
			{
				virtualView.IsChecked = platformView.State == NSCellStateValue.On;
				SyncSiblingRadioStates(platformView);
				// AppKit unchecks sibling NSButtonType.Radio buttons in the same Superview after Activated returns.
				CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
				{
					if (((IElementHandler)this).VirtualView is not null &&
						((IElementHandler)this).PlatformView is NSButton currentButton)
					{
						SyncSiblingRadioStates(currentButton);
					}
				});
			}
		}
		finally
		{
			_updating = false;
		}
	}

	static void SyncSiblingRadioStates(NSButton currentButton)
	{
		if (currentButton.Superview is { } superview)
		{
			foreach (var sibling in superview.Subviews)
			{
				if (sibling is MacOSRadioButton radioSibling)
					radioSibling.SyncState?.Invoke();
			}
		}
	}

	public static new void MapBackground(IViewHandler handler, IView view)
	{
		if (handler is RadioButtonHandler { _isTemplated: true })
		{
			if (((IElementHandler)handler).PlatformView is NSView pv && pv.Layer != null)
				pv.Layer.BackgroundColor = null;
			return;
		}

		MacOSViewHandler<IRadioButton, NSButton>.MapBackground(handler, view);
	}

	public static void MapIsChecked(RadioButtonHandler handler, IRadioButton view)
	{
		if (handler._updating || ((IElementHandler)handler).PlatformView is not NSButton platformView)
			return;

		platformView.State = view.IsChecked ? NSCellStateValue.On : NSCellStateValue.Off;
		if (handler._isTemplated)
			NSAccessibility.PostNotification(platformView, ValueChangedNotificationName);
	}

	public static void MapTextColor(RadioButtonHandler handler, IRadioButton view)
	{
		if (!handler._isTemplated &&
			((IElementHandler)handler).PlatformView is NSButton platformView &&
			view is ITextStyle textStyle && textStyle.TextColor != null)
		{
			platformView.ContentTintColor = textStyle.TextColor.ToPlatformColor();
		}
	}

	public static void MapControlTemplate(RadioButtonHandler handler, IRadioButton view)
		=> handler.UpdateContent();

	public static void MapContent(RadioButtonHandler handler, IRadioButton view)
		=> handler.UpdateContent();

	void UpdateContent()
	{
		if (_adjustingTemplate ||
			((IElementHandler)this).PlatformView is not NSButton platformView ||
			((IElementHandler)this).VirtualView is not IRadioButton virtualView)
		{
			return;
		}

		// Changing ControlTemplate here re-enters UpdateContent through MapControlTemplate; skip that nested
		// pass so this call completes one update (and posts one accessibility notification).
		bool shouldBeTemplated;
		_adjustingTemplate = true;
		try
		{
			ReleaseInjectedTemplate(virtualView);
			shouldBeTemplated = ShouldUseTemplate(virtualView);
			if (shouldBeTemplated)
				EnsureTemplateApplied(virtualView);
		}
		finally
		{
			_adjustingTemplate = false;
		}

		_isTemplated = shouldBeTemplated;

		if (_isTemplated)
		{
			if (!_nativeChromeCleared)
				ConfigureTemplatedChrome(platformView);

			var presented = virtualView.PresentedContent;
			if (!ReferenceEquals(presented, _templatedContentView) || _templatedPlatformView?.Superview != platformView)
			{
				foreach (var subview in platformView.Subviews)
					subview.RemoveFromSuperview();

				// ToMacOSPlatform always creates new handlers, so release the outgoing tree first.
				ReleaseTemplatedContent();

				if (presented is IView contentView && MauiContext != null)
				{
					_templatedContentView = contentView;
					_templatedPlatformView = contentView.ToMacOSPlatform(MauiContext);
					platformView.AddSubview(_templatedPlatformView);
				}
			}

			MapIsChecked(this, virtualView);
			MapBackground(this, virtualView);
			platformView.InvalidateIntrinsicContentSize();
			platformView.NeedsLayout = true;
			virtualView.InvalidateMeasure();
			return;
		}

		// Native untemplated NSButton radio
		ReleaseTemplatedContent();

		if (_nativeChromeCleared)
			RestoreNativeChrome(platformView);

		ApplyNativeContent(virtualView);
		MapIsChecked(this, virtualView);
		MapTextColor(this, virtualView);
		MapBackground(this, virtualView);
		platformView.InvalidateIntrinsicContentSize();
		platformView.NeedsLayout = true;
		virtualView.InvalidateMeasure();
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
		public Func<bool>? IsCheckedValue { get; set; }
		public Action? SyncState { get; set; }

		public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

		public override NSView? HitTest(CGPoint point) =>
			IsTemplated?.Invoke() == true ? (Frame.Contains(point) ? this : null) : base.HitTest(point);

		public override string? AccessibilityRole =>
			IsTemplated?.Invoke() == true ? NSAccessibilityRoles.RadioButtonRole : base.AccessibilityRole;

		public override NSObject? AccessibilityValue
		{
			get => IsTemplated?.Invoke() == true
				? NSNumber.FromInt32((IsCheckedValue?.Invoke() ?? (State == NSCellStateValue.On)) ? 1 : 0)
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
