using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using XControl = global::Windows.UI.Xaml.Controls.Control;
using XGrid = global::Windows.UI.Xaml.Controls.Grid;
using XVisibility = global::Windows.UI.Xaml.Visibility;

namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>
/// The window's content: the page with modal pages layered over it. Covered layers are collapsed,
/// so neither a pointer nor a gamepad can reach them.
/// </summary>
internal sealed class ModalHost
{
    sealed record Modal(object Page, Border Layer)
    {
        public XControl? PreviousFocus { get; set; }
    }

    readonly Border _page = new();
    readonly List<Modal> _modals = new();
    readonly FadeTransition _transition = new();

    public ModalHost() => Root.Children.Add(_page);

    public XGrid Root { get; } = new();

    public UIElement? Page
    {
        set
        {
            _transition.Finish();
            if (ReferenceEquals(_page.Child, value))
                return;
            _page.Child = value;
            if (value is not null && _modals.Count == 0)
                PageFocus.MoveInto(value, isCurrent: () => ReferenceEquals(_page.Child, value) && _modals.Count == 0);
        }
    }

    Border Top => _modals.Count > 0 ? _modals[_modals.Count - 1].Layer : _page;

    public void Push(object page, Func<UIElement> createView) => _ = PushAsync(page, createView, false);

    public Task PushAsync(object page, Func<UIElement> createView, bool animated)
    {
        _transition.Finish();
        if (_modals.Exists(m => ReferenceEquals(m.Page, page)))
            return Task.CompletedTask;

        var view = createView();
        var modal = new Modal(page, new Border { Child = view })
        {
            PreviousFocus = FocusManager.GetFocusedElement() as XControl,
        };
        Top.Visibility = XVisibility.Collapsed;
        _modals.Add(modal);
        Root.Children.Add(modal.Layer);
        var completion = new TaskCompletionSource();
        _transition.Start(modal.Layer, animated, () =>
        {
            try
            {
                PageFocus.MoveInto(view);
                completion.TrySetResult();
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        });
        return completion.Task;
    }

    public void Pop(object page) => _ = PopAsync(page, false);

    public Task PopAsync(object page, bool animated)
    {
        _transition.Finish();
        var index = _modals.FindIndex(m => ReferenceEquals(m.Page, page));
        if (index < 0)
            return Task.CompletedTask;

        var modal = _modals[index];
        var wasTop = index == _modals.Count - 1;
        _modals.RemoveAt(index);
        Root.Children.Remove(modal.Layer);
        modal.Layer.Child = null;

        if (wasTop)
        {
            Top.Visibility = XVisibility.Visible;
            var top = Top;
            var completion = new TaskCompletionSource();
            _transition.Start(top, animated, () =>
            {
                try
                {
                    PageFocus.Restore(modal.PreviousFocus, top);
                    completion.TrySetResult();
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
            });
            return completion.Task;
        }
        else
        {
            // The modal above remembered something on the page that just went away.
            _modals[index].PreviousFocus = modal.PreviousFocus;
        }
        return Task.CompletedTask;
    }

    /// <summary>Drops layers MAUI removed without reporting a pop, as when the window's page is replaced.</summary>
    public void RetainOnly(IReadOnlyList<object> pages)
    {
        foreach (var modal in _modals.ToArray())
        {
            if (!pages.Any(p => ReferenceEquals(p, modal.Page)))
                Pop(modal.Page);
        }
    }

    public void Clear()
    {
        _transition.Finish();
        RetainOnly(Array.Empty<object>());
    }
}
