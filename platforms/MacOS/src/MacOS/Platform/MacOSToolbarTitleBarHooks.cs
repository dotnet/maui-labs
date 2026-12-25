using System.Runtime.CompilerServices;
using Microsoft.Maui.Platforms.MacOS.Handlers;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

/// <summary>
/// The window TitleBar's per-toolbar state, kept beside <see cref="MacOSToolbarManager"/> rather than on it so the
/// toolbar manager's own file stays independent of the TitleBar.
/// </summary>
static class MacOSToolbarTitleBarHooks
{
    sealed class State
    {
        public bool OmitDefaultTitle;
        public Action? Refreshing;
        public Action? Refreshed;
    }

    static readonly ConditionalWeakTable<MacOSToolbarManager, State> s_states = new();

    /// <summary>Rebuilds a toolbar's items; set by <see cref="MacOSToolbarManager"/>.</summary>
    internal static Action<MacOSToolbarManager>? Refresh;

    /// <summary>Subscribes to a toolbar's rebuilds: before (which can attach or detach the toolbar) and after.</summary>
    internal static void Subscribe(MacOSToolbarManager toolbar, Action refreshing, Action refreshed)
    {
        var state = s_states.GetOrCreateValue(toolbar);
        state.Refreshing += refreshing;
        state.Refreshed += refreshed;
    }

    internal static void Unsubscribe(MacOSToolbarManager toolbar, Action refreshing, Action refreshed)
    {
        if (!s_states.TryGetValue(toolbar, out var state))
            return;
        state.Refreshing -= refreshing;
        state.Refreshed -= refreshed;
    }

    /// <summary>
    /// While a window TitleBar is visible its title is the window's visible title, so the default layout's centred
    /// page-title item is left out. An explicit <c>TitleLayoutItem</c> is kept, and <c>NSWindow.Title</c> still follows
    /// the page title.
    /// </summary>
    internal static void SetOmitDefaultTitle(MacOSToolbarManager toolbar, bool omit)
    {
        var state = s_states.GetOrCreateValue(toolbar);
        if (state.OmitDefaultTitle == omit)
            return;
        state.OmitDefaultTitle = omit;
        Refresh?.Invoke(toolbar);
    }

    internal static bool OmitsDefaultTitle(MacOSToolbarManager toolbar) =>
        s_states.TryGetValue(toolbar, out var state) && state.OmitDefaultTitle;

    internal static void RaiseRefreshing(MacOSToolbarManager toolbar)
    {
        if (s_states.TryGetValue(toolbar, out var state))
            state.Refreshing?.Invoke();
    }

    internal static void RaiseRefreshed(MacOSToolbarManager toolbar)
    {
        if (s_states.TryGetValue(toolbar, out var state))
            state.Refreshed?.Invoke();
    }
}
