using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Tests;

// Runs against the pinned MAUI assets: net10.0 uses 10.0.110 and net11.0 uses 11.0.10. A failure in the shape test
// means upstream changed the default template, so the interim adapter can be revisited or removed.
public class TitleBarTemplateAdapterTests
{
	static View Root(TitleBar titleBar) => (View)((IContentView)titleBar).PresentedContent!;

	[Fact]
	public void DefaultTemplate_HasTheShapeTheAdapterExpects()
	{
		var titleBar = new TitleBar();
		var root = Root(titleBar);

		Assert.Equal(new Thickness(0, 0, 150, 0), root.Margin);
		var adapter = TitleBarTemplateAdapter.TryCreate(titleBar, out var diagnostic);

		Assert.NotNull(adapter);
		Assert.Null(diagnostic);
		Assert.Same(root, adapter!.Root);
		var states = VisualStateManager.GetVisualStateGroups(root).SelectMany(group => group.States).Select(state => state.Name);
		Assert.Contains("TitleBarTitleActive", states);
		Assert.Contains("TitleBarTitleInactive", states);
	}

	[Fact]
	public void Apply_ReplacesTheReservationInBothFlowDirections_AndRestoreBringsItBack()
	{
		var titleBar = new TitleBar();
		var root = Root(titleBar);
		var adapter = TitleBarTemplateAdapter.TryCreate(titleBar, out _)!;

		adapter.Apply(new Thickness(77, 0, 0, 0));
		Assert.Equal(new Thickness(77, 0, 0, 0), root.Margin);

		titleBar.FlowDirection = FlowDirection.RightToLeft;
		Assert.Equal(new Thickness(77, 0, 0, 0), root.Margin);

		adapter.Apply(new Thickness(0, 0, 77, 0));
		Assert.Equal(new Thickness(0, 0, 77, 0), root.Margin);

		adapter.Restore();
		Assert.False(adapter.IsApplied);
		Assert.Equal(new Thickness(150, 0, 0, 0), root.Margin);
		titleBar.FlowDirection = FlowDirection.LeftToRight;
		Assert.Equal(new Thickness(0, 0, 150, 0), root.Margin);

		// A restored adapter matches the template shape again, so it can be recreated.
		Assert.NotNull(TitleBarTemplateAdapter.TryCreate(titleBar, out _));
	}

	[Fact]
	public void DefaultTemplateWithoutMarginSetters_IsSupported_BySettingTheRootMargin()
	{
		// The expected upstream fix compiles the two Margin setters for Windows only: same root and states, no setters.
		var titleBar = new TitleBar();
		var root = Root(titleBar);
		StripFlowDirectionMarginSetters(root);
		Assert.Equal(new Thickness(0), root.Margin);
		Assert.False(root.IsSet(View.MarginProperty));

		var adapter = TitleBarTemplateAdapter.TryCreate(titleBar, out var diagnostic);

		Assert.NotNull(adapter);
		Assert.Null(diagnostic);
		Assert.True(adapter!.SetsRootMargin);
		Assert.Same(TitleBar.DefaultTemplate, titleBar.ControlTemplate);

		adapter.Apply(new Thickness(78, 0, 0, 0));
		Assert.Equal(new Thickness(78, 0, 0, 0), root.Margin);

		// A flow-direction change re-enters the (now setter-less) states without undoing the margin.
		titleBar.FlowDirection = FlowDirection.RightToLeft;
		Assert.Equal(new Thickness(78, 0, 0, 0), root.Margin);
		adapter.Apply(TitleBarTemplateAdapter.MarginFor(78, 0, effectiveRightToLeft: true));
		Assert.Equal(new Thickness(0, 0, 78, 0), root.Margin);

		adapter.Apply(Thickness.Zero);
		Assert.Equal(Thickness.Zero, root.Margin);

		adapter.Restore();
		Assert.False(root.IsSet(View.MarginProperty));
		Assert.Equal(new Thickness(0), root.Margin);
	}

	[Fact]
	public void InheritedRightToLeft_GetsTheInsetOnTheTrafficLightSide_InWhicheverStateIsActive()
	{
		var titleBar = new TitleBar();
		var window = new Window(new ContentPage()) { TitleBar = titleBar };
		window.FlowDirection = FlowDirection.RightToLeft;
		var root = Root(titleBar);
		var flowGroup = VisualStateManager.GetVisualStateGroups(root).Single(g => g.Name == TitleBarTemplateAdapter.FlowDirectionGroupName);

		Assert.Equal(FlowDirection.MatchParent, titleBar.FlowDirection);
		Assert.True(TitleBarTemplateAdapter.IsEffectivelyRightToLeft(titleBar));
		// Controls follows only the local FlowDirection, so the template is in the LTR state while mirrored.
		Assert.Equal(TitleBarTemplateAdapter.LeftToRightState, flowGroup.CurrentState?.Name);

		var adapter = TitleBarTemplateAdapter.TryCreate(titleBar, out _)!;
		// Traffic lights on the physical left; mirrored, that is the template root's trailing (Right) edge.
		adapter.Apply(TitleBarTemplateAdapter.MarginFor(78, 0, TitleBarTemplateAdapter.IsEffectivelyRightToLeft(titleBar)));
		Assert.Equal(new Thickness(0, 0, 78, 0), root.Margin);

		VisualStateManager.GoToState(root, TitleBarTemplateAdapter.RightToLeftState);
		Assert.Equal(new Thickness(0, 0, 78, 0), root.Margin);
		GC.KeepAlive(window);
	}

	[Fact]
	public void Apply_ReentersTheStateOnlyWhenTheInsetChanges()
	{
		var titleBar = new TitleBar();
		var root = Root(titleBar);
		var adapter = TitleBarTemplateAdapter.TryCreate(titleBar, out _)!;
		var inline = new Thickness(78, 0, 0, 0);
		var marginChanges = 0;
		root.PropertyChanged += (_, e) => marginChanges += e.PropertyName == View.MarginProperty.PropertyName ? 1 : 0;

		adapter.Apply(inline);
		Assert.Equal(1, adapter.ReentryCount);
		Assert.Equal(inline, root.Margin);
		var changesAfterInline = marginChanges;

		// Layout passes re-apply the same inset: no state switch, no margin change.
		adapter.Apply(inline);
		adapter.Apply(new Thickness(78, 0, 0, 0));
		Assert.Equal(1, adapter.ReentryCount);
		Assert.Equal(changesAfterInline, marginChanges);

		// Stacked (or full screen): the inset is gone and takes effect immediately.
		adapter.Apply(Thickness.Zero);
		Assert.Equal(2, adapter.ReentryCount);
		Assert.Equal(Thickness.Zero, root.Margin);

		adapter.Apply(inline);
		Assert.Equal(3, adapter.ReentryCount);
		Assert.Equal(inline, root.Margin);
	}

	[Fact]
	public void DefaultTemplateWhoseStatesSetSomethingElse_IsANoOpWithADiagnostic()
	{
		// A reservation moved to another property is an unknown shape, not the setter-less one.
		var titleBar = new TitleBar();
		var root = Root(titleBar);
		StripFlowDirectionMarginSetters(root, new Setter { Property = Layout.PaddingProperty, TargetName = TitleBar.TemplateRootName, Value = new Thickness(0, 0, 150, 0) });

		Assert.Null(TitleBarTemplateAdapter.TryCreate(titleBar, out var diagnostic));
		Assert.NotNull(diagnostic);
		Assert.False(root.IsSet(View.MarginProperty));
	}

	static void StripFlowDirectionMarginSetters(View root, Setter? replacement = null)
	{
		// Rebuild the groups without the Margin setters. Replacing the list unapplies the old state's setters, as if
		// the template had never had them.
		var groups = new VisualStateGroupList();
		foreach (var group in VisualStateManager.GetVisualStateGroups(root))
		{
			var copy = new VisualStateGroup { Name = group.Name };
			foreach (var state in group.States)
			{
				var stateCopy = new VisualState { Name = state.Name, TargetType = state.TargetType };
				foreach (var setter in state.Setters.Where(setter => group.Name != TitleBarTemplateAdapter.FlowDirectionGroupName))
					stateCopy.Setters.Add(new Setter { Property = setter.Property, TargetName = setter.TargetName, Value = setter.Value });
				if (replacement != null && group.Name == TitleBarTemplateAdapter.FlowDirectionGroupName)
					stateCopy.Setters.Add(new Setter { Property = replacement.Property, TargetName = replacement.TargetName, Value = replacement.Value });
				copy.States.Add(stateCopy);
			}
			groups.Add(copy);
		}
		VisualStateManager.SetVisualStateGroups(root, groups);
		VisualStateManager.GoToState(root, TitleBarTemplateAdapter.LeftToRightState);
	}

	[Fact]
	public void CustomTemplate_IsNotAdapted_AndNeedsNoDiagnostic()
	{
		var titleBar = new TitleBar
		{
			ControlTemplate = new ControlTemplate(() =>
			{
				var root = new Grid();
				Microsoft.Maui.Controls.Internals.NameScope.SetNameScope(root, new Microsoft.Maui.Controls.Internals.NameScope());
				return root;
			}),
		};

		Assert.Null(TitleBarTemplateAdapter.TryCreate(titleBar, out var diagnostic));
		Assert.Null(diagnostic);
	}

	[Fact]
	public void UnexpectedDefaultTemplateShape_IsANoOpWithADiagnostic()
	{
		var titleBar = new TitleBar();
		var root = Root(titleBar);
		var group = VisualStateManager.GetVisualStateGroups(root).Single(g => g.Name == TitleBarTemplateAdapter.FlowDirectionGroupName);
		group.States.Single(state => state.Name == TitleBarTemplateAdapter.LeftToRightState).Setters[0].Value = new Thickness(0, 0, 120, 0);

		Assert.Null(TitleBarTemplateAdapter.TryCreate(titleBar, out var diagnostic));
		Assert.NotNull(diagnostic);
		Assert.Equal(new Thickness(0, 0, 150, 0), root.Margin);
	}
}
