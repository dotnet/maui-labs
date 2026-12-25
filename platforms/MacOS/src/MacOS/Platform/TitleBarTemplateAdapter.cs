using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

/// <summary>
/// Interim adapter for the space that the default <see cref="TitleBar"/> template reserves for the Windows caption
/// buttons on every TFM except Mac Catalyst (a 150 pt <c>PART_Root</c> margin set by its FlowDirectionGroup states).
/// It gives that room to the AppKit traffic lights instead, per TitleBar instance; the template reference is never
/// changed. Two shapes of the default template are supported:
/// <list type="bullet">
/// <item><description>the pinned shape (MAUI 10.0.110 and 11.0.10): both flow-direction states have one
/// <c>PART_Root</c> Margin setter with the Windows value. Both setters are rewritten;</description></item>
/// <item><description>the expected upstream fix, where those setters are compiled for Windows only: the states exist
/// but set no Margin, so <c>PART_Root.Margin</c> is set directly.</description></item>
/// </list>
/// Any other shape is left alone, with a diagnostic.
/// </summary>
/// <remarks>
/// TODO: remove once the pinned MAUI versions make the reservation Windows-only and expose a platform inset
/// (platforms/MacOS/docs/design/window-titlebar.md §11). The MacOS.Tests shape test fails when upstream changes it.
/// </remarks>
internal sealed class TitleBarTemplateAdapter
{
	internal const string FlowDirectionGroupName = "FlowDirectionGroup";
	internal const string LeftToRightState = "TitleBarLeftToRight";
	internal const string RightToLeftState = "TitleBarRightToLeft";

	static readonly Thickness WindowsLeftToRight = new(0, 0, 150, 0);
	static readonly Thickness WindowsRightToLeft = new(150, 0, 0, 0);

	readonly View _root;
	readonly VisualStateGroup? _group;
	readonly Setter? _leftToRight;
	readonly Setter? _rightToLeft;
	readonly bool _rootMarginWasSet;
	readonly Thickness _originalRootMargin;
	Thickness _applied;

	TitleBarTemplateAdapter(View root, VisualStateGroup group, Setter leftToRight, Setter rightToLeft)
	{
		_root = root;
		_group = group;
		_leftToRight = leftToRight;
		_rightToLeft = rightToLeft;
	}

	TitleBarTemplateAdapter(View root)
	{
		_root = root;
		_rootMarginWasSet = root.IsSet(View.MarginProperty);
		_originalRootMargin = root.Margin;
	}

	internal View Root => _root;

	internal bool IsApplied { get; private set; }

	/// <summary>True for the setter-less shape, where <c>PART_Root.Margin</c> is set directly.</summary>
	internal bool SetsRootMargin => _group == null;

	/// <summary>How often a state was re-entered to apply rewritten setters; unchanged insets don't re-enter.</summary>
	internal int ReentryCount { get; private set; }

	/// <summary>
	/// Creates the adapter for <paramref name="titleBar"/>'s current template root. Returns null, with no diagnostic,
	/// for a custom template, and null with a diagnostic when the default template has an unknown shape.
	/// </summary>
	internal static TitleBarTemplateAdapter? TryCreate(TitleBar titleBar, out string? diagnostic)
	{
		diagnostic = null;
		if (!ReferenceEquals(titleBar.ControlTemplate, TitleBar.DefaultTemplate))
			return null;

		if (((IContentView)titleBar).PresentedContent is not View root)
		{
			diagnostic = "the default template has no root view";
			return null;
		}

		if (!ReferenceEquals(root.FindByName(TitleBar.TemplateRootName), root))
		{
			diagnostic = $"the template root isn't named {TitleBar.TemplateRootName}";
			return null;
		}

		var flowGroups = VisualStateManager.GetVisualStateGroups(root).Where(group => group.Name == FlowDirectionGroupName).ToList();
		if (flowGroups.Count != 1)
		{
			diagnostic = $"expected one {FlowDirectionGroupName}, found {flowGroups.Count}";
			return null;
		}

		var group = flowGroups[0];
		if (group.States.Count != 2 ||
			group.States.FirstOrDefault(state => state.Name == LeftToRightState) is not { } leftToRight ||
			group.States.FirstOrDefault(state => state.Name == RightToLeftState) is not { } rightToLeft)
		{
			diagnostic = $"{FlowDirectionGroupName} doesn't have exactly the states {LeftToRightState} and {RightToLeftState}";
			return null;
		}

		if (!HasMarginSetter(leftToRight) && !HasMarginSetter(rightToLeft))
			return new TitleBarTemplateAdapter(root);

		if (WindowsMarginSetter(leftToRight, WindowsLeftToRight) is { } ltrSetter &&
			WindowsMarginSetter(rightToLeft, WindowsRightToLeft) is { } rtlSetter)
			return new TitleBarTemplateAdapter(root, group, ltrSetter, rtlSetter);

		diagnostic = $"each {FlowDirectionGroupName} state must have either no Margin setter or exactly one " +
			$"{TitleBar.TemplateRootName} Margin setter with the 150 pt Windows caption-button value";
		return null;
	}

	static bool HasMarginSetter(VisualState state) => state.Setters.Any(setter => setter.Property == View.MarginProperty);

	static Setter? WindowsMarginSetter(VisualState state, Thickness expected)
	{
		if (state.Setters.Count != 1)
			return null;

		var setter = state.Setters[0];
		return setter.Property == View.MarginProperty &&
			setter.TargetName == TitleBar.TemplateRootName &&
			setter.Value is Thickness value && value == expected
			? setter
			: null;
	}

	/// <summary>
	/// The margin for physical insets on each side. The TitleBar mirrors its template root when its effective flow
	/// direction is RTL, so Left is the leading edge: the traffic-light side's inset goes to whichever edge is there.
	/// </summary>
	internal static Thickness MarginFor(double physicalLeft, double physicalRight, bool effectiveRightToLeft) =>
		effectiveRightToLeft
			? new Thickness(physicalRight, 0, physicalLeft, 0)
			: new Thickness(physicalLeft, 0, physicalRight, 0);

	/// <summary>Whether <paramref name="titleBar"/> lays out right to left, including a direction it inherits.</summary>
	internal static bool IsEffectivelyRightToLeft(TitleBar titleBar) =>
		((IVisualElementController)titleBar).EffectiveFlowDirection.HasFlag(EffectiveFlowDirection.RightToLeft);

	/// <summary>
	/// Replaces the Windows reservation with <paramref name="margin"/>. Both states get the same value: a TitleBar
	/// whose FlowDirection is MatchParent under an RTL parent is in the LTR state while its layout is mirrored, so the
	/// caller computes one value from the effective direction. An unchanged value does nothing, so layout passes that
	/// re-apply it can't cause state churn.
	/// </summary>
	internal void Apply(Thickness margin)
	{
		if (IsApplied && _applied == margin)
			return;

		_applied = margin;
		IsApplied = true;
		if (SetsRootMargin)
		{
			_root.Margin = margin;
			return;
		}

		_leftToRight!.Value = margin;
		_rightToLeft!.Value = margin;
		Reenter();
	}

	/// <summary>Restores the template's own values.</summary>
	internal void Restore()
	{
		if (!IsApplied)
			return;

		IsApplied = false;
		if (SetsRootMargin)
		{
			if (_rootMarginWasSet)
				_root.Margin = _originalRootMargin;
			else
				_root.ClearValue(View.MarginProperty);
			return;
		}

		_leftToRight!.Value = WindowsLeftToRight;
		_rightToLeft!.Value = WindowsRightToLeft;
		Reenter();
	}

	// GoToState returns early for the current state, so a rewritten setter only applies after leaving and re-entering.
	void Reenter()
	{
		var current = _group!.CurrentState?.Name;
		if (current is not (LeftToRightState or RightToLeftState))
			return;

		ReentryCount++;
		VisualStateManager.GoToState(_root, current == LeftToRightState ? RightToLeftState : LeftToRightState);
		VisualStateManager.GoToState(_root, current);
	}
}
