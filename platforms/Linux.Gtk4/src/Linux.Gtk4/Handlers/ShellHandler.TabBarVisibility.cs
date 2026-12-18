using System.ComponentModel;
using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

public partial class ShellHandler
{
	readonly List<BindableObject> _tabBarVisibilitySources = new();

	/// <summary>
	/// Shows the tabs when the current item has more than one section and the displayed page's
	/// effective <see cref="Shell.TabBarIsVisibleProperty"/> allows it. Like the other platforms,
	/// the value comes from the first of the page, ShellContent, ShellSection, ShellItem and Shell
	/// that sets it.
	/// </summary>
	void UpdateTabBarVisibility()
	{
		if (_notebook == null)
			return;

		var shell = VirtualView;
		var item = shell?.CurrentItem;
		var section = item?.CurrentItem;
		BindableObject?[] sources = [shell?.CurrentPage, section?.CurrentItem, section, item, shell];
		ObserveTabBarVisibilitySources(sources);

		var visible = true;
		foreach (var source in sources)
		{
			if (source?.IsSet(Shell.TabBarIsVisibleProperty) == true)
			{
				visible = Shell.GetTabBarIsVisible(source);
				break;
			}
		}
		_notebook.SetShowTabs(item != null && item.Items.Count > 1 && visible);
	}

	void ObserveTabBarVisibilitySources(IEnumerable<BindableObject?> sources)
	{
		var next = sources.OfType<BindableObject>().Distinct().ToList();
		if (next.SequenceEqual(_tabBarVisibilitySources))
			return;
		foreach (var source in _tabBarVisibilitySources)
			source.PropertyChanged -= OnTabBarVisibilitySourceChanged;
		_tabBarVisibilitySources.Clear();
		_tabBarVisibilitySources.AddRange(next);
		foreach (var source in _tabBarVisibilitySources)
			source.PropertyChanged += OnTabBarVisibilitySourceChanged;
	}

	void OnTabBarVisibilitySourceChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == Shell.TabBarIsVisibleProperty.PropertyName)
			UpdateTabBarVisibility();
	}
}
