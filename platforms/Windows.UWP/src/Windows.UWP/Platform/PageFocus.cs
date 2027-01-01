using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using XControl = global::Windows.UI.Xaml.Controls.Control;

namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>Keeps gamepad and keyboard focus on the visible page after navigation.</summary>
internal static class PageFocus
{
    public static void MoveInto(UIElement page, XControl? fallback = null, Func<bool>? isCurrent = null) =>
        // Wait until the new page has been loaded and laid out.
        _ = page.Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
        {
            // Leave someone who is moving between tab headers where they are.
            if (isCurrent?.Invoke() == false || FocusManager.GetFocusedElement() is PivotHeaderItem)
                return;

            page.UpdateLayout();
            var target = FocusManager.FindFirstFocusableElement(page) as XControl ?? fallback;
            target?.Focus(FocusState.Programmatic);
        });

    /// <summary>Puts focus back where it was, if that element can still take it.</summary>
    public static void Restore(XControl? previous, UIElement page) =>
        _ = page.Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
        {
            page.UpdateLayout();
            if (previous?.Focus(FocusState.Programmatic) != true)
                MoveInto(page);
        });
}
