using System.ComponentModel;
using AppKit;
using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

internal static class TextFlowDirection
{
    internal static bool IsRightToLeft(IElement view)
    {
        if (view is IVisualElementController controller)
            return controller.EffectiveFlowDirection.HasFlag(EffectiveFlowDirection.RightToLeft);

        for (IElement? element = view; element != null; element = element.Parent)
        {
            if (element is IView { FlowDirection: not FlowDirection.MatchParent } candidate)
                return candidate.FlowDirection == FlowDirection.RightToLeft;
        }
        return false;
    }

    internal static NSTextAlignment Alignment(IView view, TextAlignment alignment) => alignment switch
    {
        TextAlignment.Center => NSTextAlignment.Center,
        TextAlignment.End => IsRightToLeft(view) ? NSTextAlignment.Left : NSTextAlignment.Right,
        _ => IsRightToLeft(view) ? NSTextAlignment.Right : NSTextAlignment.Left,
    };
}

// Parent direction changes don't necessarily map the child's FlowDirection property.
internal sealed class TextFlowDirectionObserver(IElement view, Action changed) : IDisposable
{
    readonly List<INotifyPropertyChanged> _observed = [];
    int _generation;

    internal void Observe()
    {
        Dispose();
        for (IElement? element = view; element != null; element = element.Parent)
        {
            if (element is INotifyPropertyChanged observable)
            {
                _observed.Add(observable);
                observable.PropertyChanged += OnPropertyChanged;
            }
        }
    }

    void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IElement.Parent))
            Observe();
        if (e.PropertyName is nameof(IView.FlowDirection) or nameof(IElement.Parent))
        {
            changed();
            // MAUI/native propagation can update a field again after the parent's notification.
            var generation = _generation;
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (generation == _generation)
                    changed();
            });
        }
    }

    public void Dispose()
    {
        _generation++;
        foreach (var observable in _observed)
            observable.PropertyChanged -= OnPropertyChanged;
        _observed.Clear();
    }
}
