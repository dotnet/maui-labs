using System.Text;
using System.Threading;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

/// <summary>
/// Shell tab bar colors. The tabs are a <see cref="Gtk.Notebook"/>, whose header and tab nodes
/// a widget-level CSS provider can't reach, so the effective <see cref="ShellAppearance"/> is
/// applied through a display provider scoped to this handler's notebook by a unique CSS class.
/// </summary>
public partial class ShellHandler
{
	static int s_tabBarClassCounter;

	readonly string _tabBarCssClass = $"maui-shell-tabs-{Interlocked.Increment(ref s_tabBarClassCounter)}";
	Gtk.CssProvider? _tabBarCssProvider;
	Gdk.Display? _tabBarCssDisplay;
	string _tabBarCss = string.Empty;

	void ConnectTabBarAppearance()
	{
		if (_notebook == null || _tabBarCssProvider != null)
			return;
		var display = _notebook.GetDisplay() ?? Gdk.Display.GetDefault();
		if (display == null)
			return;
		_notebook.AddCssClass(_tabBarCssClass);
		_tabBarCssProvider = Gtk.CssProvider.New();
		_tabBarCssProvider.LoadFromString(_tabBarCss);
		_tabBarCssDisplay = display;
		// Above the theme and the application-wide defaults, like the paned rule in ConnectHandler.
		Gtk.StyleContext.AddProviderForDisplay(display, _tabBarCssProvider,
			Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION + 1);
	}

	void DisconnectTabBarAppearance()
	{
		_notebook?.RemoveCssClass(_tabBarCssClass);
		if (_tabBarCssProvider != null && _tabBarCssDisplay != null)
			Gtk.StyleContext.RemoveProviderForDisplay(_tabBarCssDisplay, _tabBarCssProvider);
		_tabBarCssProvider?.Dispose();
		_tabBarCssProvider = null;
		_tabBarCssDisplay = null;
		_tabBarCss = string.Empty;
	}

	/// <summary>
	/// Applies the effective tab bar colors, falling back from the TabBar* colors to the
	/// Shell-level ones like the other platforms. <see langword="null"/> restores the theme.
	/// </summary>
	internal void UpdateTabBarAppearance(ShellAppearance? appearance)
	{
		// Like Android and iOS, the selected text and the selection accent fall back to each other.
		var title = appearance?.TabBarTitleColor ?? appearance?.TitleColor;
		var foreground = appearance?.TabBarForegroundColor ?? appearance?.ForegroundColor;
		var css = BuildTabBarCss(_tabBarCssClass,
			background: appearance?.TabBarBackgroundColor ?? appearance?.BackgroundColor,
			title: title ?? foreground,
			unselected: appearance?.TabBarUnselectedColor ?? appearance?.UnselectedColor,
			indicator: foreground ?? title);
		if (css == _tabBarCss)
			return;
		_tabBarCss = css;
		_tabBarCssProvider?.LoadFromString(css);
	}

	internal static string BuildTabBarCss(string cssClass, Color? background, Color? title, Color? unselected, Color? indicator)
	{
		// This provider outranks the theme regardless of specificity, so rules for one state must not
		// match the others: an unselected color or the hover underline would otherwise replace the
		// theme's selected-tab color and indicator.
		var tabs = $"notebook.{cssClass} > header > tabs > tab";
		var css = new StringBuilder();
		if (background != null)
		{
			css.Append($"notebook.{cssClass} > header {{ background-color: {ToGtkColor(background)}; background-image: none; }}\n");
			// The theme's hover fill and underline are fixed greys; derive them from the text color.
			css.Append($"{tabs}:hover {{ background-color: alpha(currentColor, 0.08); }}\n");
			css.Append($"notebook.{cssClass} > header.top > tabs > tab:hover:not(:checked) {{ box-shadow: inset 0 -4px alpha(currentColor, 0.25); }}\n");
		}
		if (unselected != null)
			css.Append($"{tabs}:not(:checked) {{ color: {ToGtkColor(unselected)}; }}\n");
		if (title != null)
			css.Append($"{tabs}:checked {{ color: {ToGtkColor(title)}; }}\n");
		if (indicator != null)
			css.Append($"notebook.{cssClass} > header.top > tabs > tab:checked {{ box-shadow: inset 0 -4px {ToGtkColor(indicator)}; }}\n");
		return css.ToString();
	}
}
