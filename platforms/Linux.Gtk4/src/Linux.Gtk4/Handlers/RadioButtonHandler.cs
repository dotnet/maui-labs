using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

public partial class RadioButtonHandler : GtkViewHandler<IRadioButton, Gtk.CheckButton>
{
	static readonly ControlTemplate s_injectedDefaultTemplate = new(() => RadioButton.DefaultTemplate.CreateContent());
	static readonly Dictionary<string, WeakReference<NativeGroup>> NamedGroups = new();
	static readonly ConditionalWeakTable<IElement, NativeGroup> ParentGroups = new();
	IView? _templatedContent;
	bool _adjustingTemplate;
	NativeGroup? _group;
	NativeGroup? _standaloneGroup;
	bool _updatingGroup;

	sealed class NativeGroup
	{
		// Keep the anchor independent of any visible member, including the first to leave.
		public Gtk.CheckButton Anchor { get; } = Gtk.CheckButton.New();
	}

	public static IPropertyMapper<IRadioButton, RadioButtonHandler> Mapper =
		new PropertyMapper<IRadioButton, RadioButtonHandler>(ViewMapper)
		{
			[nameof(IRadioButton.IsChecked)] = MapIsChecked,
			[nameof(Microsoft.Maui.Controls.RadioButton.GroupName)] = MapGroupName,
			[nameof(IElement.Parent)] = MapGroupName,
			[nameof(IRadioButton.Content)] = MapContent,
			[nameof(TemplatedView.ControlTemplate)] = MapControlTemplate,
			[nameof(ITextStyle.Font)] = MapFont,
			[nameof(ITextStyle.CharacterSpacing)] = MapCharacterSpacing,
			[nameof(ITextStyle.TextColor)] = MapTextColor,
			[nameof(IButtonStroke.CornerRadius)] = MapCornerRadius,
			[nameof(IButtonStroke.StrokeColor)] = MapStrokeColor,
			[nameof(IButtonStroke.StrokeThickness)] = MapStrokeThickness,
		};

	public RadioButtonHandler() : base(Mapper)
	{
	}

	protected override Gtk.CheckButton CreatePlatformView()
	{
		return Gtk.CheckButton.New();
	}

	protected override void ConnectHandler(Gtk.CheckButton platformView)
	{
		base.ConnectHandler(platformView);
		platformView.OnToggled += OnToggled;
		UpdateGroup();
	}

	protected override void DisconnectHandler(Gtk.CheckButton platformView)
	{
		platformView.OnToggled -= OnToggled;
		ReleaseTemplatedContent(platformView);
		platformView.SetGroup(null);
		_group = null;
		_standaloneGroup = null;
		base.DisconnectHandler(platformView);
	}

	static bool ShouldUseTemplate(IRadioButton view) =>
		view is RadioButton rb && (rb.ResolveControlTemplate() != null || rb.Content is View);

	static void ReleaseInjectedTemplate(IRadioButton view)
	{
		if (view is RadioButton rb && rb.Content is not View &&
			ReferenceEquals(rb.ControlTemplate, s_injectedDefaultTemplate))
			rb.ClearValue(TemplatedView.ControlTemplateProperty);
	}

	void ReleaseTemplatedContent(Gtk.CheckButton button)
	{
		if (button.GetChild() != null)
			button.SetChild(null);
		_templatedContent?.DisconnectHandlers();
		_templatedContent = null;
	}

	void UpdateContent()
	{
		if (_adjustingTemplate || VirtualView is not IRadioButton view)
			return;

		_adjustingTemplate = true;
		try
		{
			ReleaseInjectedTemplate(view);
			if (view is RadioButton rb && rb.Content is View && rb.ResolveControlTemplate() == null)
				rb.ControlTemplate = s_injectedDefaultTemplate;
		}
		finally
		{
			_adjustingTemplate = false;
		}

		if (ShouldUseTemplate(view))
		{
			var presented = view.PresentedContent;
			if (!ReferenceEquals(_templatedContent, presented) || PlatformView.GetChild() == null)
			{
				ReleaseTemplatedContent(PlatformView);
				PlatformView.SetLabel(null);
				if (presented is IView content && MauiContext != null)
				{
					_templatedContent = content;
					PlatformView.SetChild((Gtk.Widget)content.ToPlatform(MauiContext));
				}
			}

			PlatformView.GetFirstChild()?.SetVisible(false);
		}
		else
		{
			ReleaseTemplatedContent(PlatformView);
			PlatformView.GetFirstChild()?.SetVisible(true);
			PlatformView.SetLabel(view.Content?.ToString() ?? "");
		}
		((IView)view).InvalidateMeasure();
	}

	public override Size GetDesiredSize(double widthConstraint, double heightConstraint) =>
		VirtualView is IRadioButton view && ShouldUseTemplate(view)
			? view.CrossPlatformMeasure(widthConstraint, heightConstraint)
			: base.GetDesiredSize(widthConstraint, heightConstraint);

	public override void PlatformArrange(Rect rect)
	{
		base.PlatformArrange(rect);
		if (VirtualView is IRadioButton view && ShouldUseTemplate(view))
			view.CrossPlatformArrange(new Rect(0, 0, rect.Width, rect.Height));
	}

	void UpdateGroup()
	{
		if (VirtualView is not Microsoft.Maui.Controls.RadioButton rb)
			return;

		NativeGroup group;
		if (!string.IsNullOrEmpty(rb.GroupName))
			group = GetNamedGroup(rb.GroupName);
		else if (((IElement)rb).Parent is { } parent)
			group = ParentGroups.GetValue(parent, static _ => new NativeGroup());
		else
			group = _standaloneGroup ??= new NativeGroup();

		if (!ReferenceEquals(_group, group))
		{
			_updatingGroup = true;
			try
			{
				PlatformView.SetGroup(null);
				_group = group;
				PlatformView.SetGroup(group.Anchor);
			}
			finally
			{
				_updatingGroup = false;
			}
		}
		MapIsChecked(this, rb);
	}

	static NativeGroup GetNamedGroup(string name)
	{
		foreach (var expired in NamedGroups.Where(pair => !pair.Value.TryGetTarget(out _)).Select(pair => pair.Key).ToArray())
			NamedGroups.Remove(expired);
		if (NamedGroups.TryGetValue(name, out var reference) && reference.TryGetTarget(out var existing))
			return existing;
		var group = new NativeGroup();
		NamedGroups[name] = new WeakReference<NativeGroup>(group);
		return group;
	}

	void OnToggled(Gtk.CheckButton sender, EventArgs args)
	{
		if (!_updatingGroup && VirtualView != null)
			VirtualView.IsChecked = sender.GetActive();
	}

	public static void MapIsChecked(RadioButtonHandler handler, IRadioButton radioButton)
	{
		if (handler.PlatformView?.GetActive() != radioButton.IsChecked)
			handler.PlatformView?.SetActive(radioButton.IsChecked);
	}

	static void MapGroupName(RadioButtonHandler handler, IRadioButton radioButton)
	{
		handler.UpdateGroup();
	}

	public static void MapContent(RadioButtonHandler handler, IRadioButton radioButton)
	{
		handler.UpdateContent();
	}

	static void MapControlTemplate(RadioButtonHandler handler, IRadioButton radioButton)
	{
		handler.UpdateContent();
	}

	public static void MapFont(RadioButtonHandler handler, IRadioButton radioButton)
	{
		if (radioButton is not ITextStyle textStyle)
			return;

		var css = handler.BuildFontCss(textStyle.Font);
		handler.UpdateCss(handler.PlatformView, css);
	}

	public static void MapCharacterSpacing(RadioButtonHandler handler, IRadioButton radioButton)
	{
		if (radioButton is ITextStyle textStyle)
			handler.UpdateCss(handler.PlatformView, $"letter-spacing: {CssPx(textStyle.CharacterSpacing)};");
	}

	public static void MapTextColor(RadioButtonHandler handler, IRadioButton radioButton)
	{
		handler.UpdateCss(handler.PlatformView,
			radioButton is ITextStyle { TextColor: not null } textStyle ? $"color: {ToGtkColor(textStyle.TextColor)};" : null);
	}

	public static void MapCornerRadius(RadioButtonHandler handler, IRadioButton radioButton)
	{
		handler.UpdateCss(handler.PlatformView,
			radioButton is IButtonStroke stroke && stroke.CornerRadius >= 0 ? $"border-radius: {stroke.CornerRadius}px;" : null);
	}

	public static void MapStrokeColor(RadioButtonHandler handler, IRadioButton radioButton)
	{
		handler.UpdateCss(handler.PlatformView,
			radioButton is IButtonStroke { StrokeColor: not null } stroke ? $"border-color: {ToGtkColor(stroke.StrokeColor)};" : null);
	}

	public static void MapStrokeThickness(RadioButtonHandler handler, IRadioButton radioButton)
	{
		handler.UpdateCss(handler.PlatformView,
			radioButton is IButtonStroke stroke && stroke.StrokeThickness >= 0
				? $"border-width: {CssPx(stroke.StrokeThickness)}; border-style: solid;" : null);
	}
}
