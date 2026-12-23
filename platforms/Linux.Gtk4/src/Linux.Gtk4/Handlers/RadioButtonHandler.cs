using Microsoft.Maui;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

public class RadioButtonHandler : GtkViewHandler<IRadioButton, Gtk.CheckButton>
{
	static readonly Dictionary<string, WeakReference<Gtk.CheckButton>> _groupLeaders = new();
	readonly Gtk.CheckButton _radioAnchor = Gtk.CheckButton.New();
	string? _groupName;

	public static IPropertyMapper<IRadioButton, RadioButtonHandler> Mapper =
		new PropertyMapper<IRadioButton, RadioButtonHandler>(ViewMapper)
		{
			[nameof(IRadioButton.IsChecked)] = MapIsChecked,
			[nameof(Microsoft.Maui.Controls.RadioButton.GroupName)] = MapGroupName,
			[nameof(IRadioButton.Content)] = MapContent,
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
		if (_groupName != null && _groupLeaders.TryGetValue(_groupName, out var leaderRef) &&
			leaderRef.TryGetTarget(out var leader) && leader == platformView)
			_groupLeaders.Remove(_groupName);
		_groupName = null;
		platformView.SetGroup(null);
		base.DisconnectHandler(platformView);
	}

	void UpdateGroup()
	{
		if (VirtualView is not Microsoft.Maui.Controls.RadioButton rb)
			return;

		var name = string.IsNullOrEmpty(rb.GroupName) ? null : rb.GroupName;
		if (_groupName != name && _groupName != null &&
			_groupLeaders.TryGetValue(_groupName, out var oldRef) &&
			oldRef.TryGetTarget(out var oldLeader) && oldLeader == PlatformView)
			_groupLeaders.Remove(_groupName);

		if (_groupName != name)
		{
			PlatformView.SetGroup(null);
			_radioAnchor.SetGroup(null);
		}

		_groupName = name;
		if (name != null && _groupLeaders.TryGetValue(name, out var leaderRef) &&
			leaderRef.TryGetTarget(out var leader) && leader != PlatformView)
		{
			PlatformView.SetGroup(leader);
		}
		else
		{
			// GTK only paints the round radio indicator when a button belongs to a group.
			// A private anchor supplies that group without grouping unrelated parents.
			PlatformView.SetGroup(_radioAnchor);
			if (name != null)
				_groupLeaders[name] = new WeakReference<Gtk.CheckButton>(PlatformView);
		}
		MapIsChecked(this, rb);
	}

	void OnToggled(Gtk.CheckButton sender, EventArgs args)
	{
		if (VirtualView != null)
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
		if (radioButton.Content is string text)
			handler.PlatformView?.SetLabel(text);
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
