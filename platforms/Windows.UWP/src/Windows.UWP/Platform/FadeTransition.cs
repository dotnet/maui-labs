using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Animation;

namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>Fades a container without changing the MAUI page's own opacity or transforms.</summary>
internal sealed class FadeTransition
{
    Storyboard? _storyboard;
    FrameworkElement? _target;
    Action? _completed;
    bool _started;

    public void Start(FrameworkElement target, bool animated, Action completed)
    {
        Finish();
        if (!animated || !new UISettings().AnimationsEnabled)
        {
            completed();
            return;
        }

        var animation = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, "Opacity");
        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Completed += OnCompleted;
        _target = target;
        _completed = completed;
        _storyboard = storyboard;
        target.Unloaded += OnUnloaded;
        if (!target.IsLoaded)
        {
            target.Loaded += OnLoaded;
            return;
        }
        Begin();
    }

    void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (_target is { } target)
            target.Loaded -= OnLoaded;
        Begin();
    }

    void OnUnloaded(object sender, RoutedEventArgs args) => Finish();

    void Begin()
    {
        try
        {
            if (_storyboard is { } storyboard)
            {
                storyboard.Begin();
                _started = true;
            }
        }
        catch
        {
            Finish();
            throw;
        }
    }

    void OnCompleted(object? sender, object args) => Finish();

    public void Finish()
    {
        var storyboard = _storyboard;
        var target = _target;
        var completed = _completed;
        var started = _started;
        _storyboard = null;
        _target = null;
        _completed = null;
        _started = false;
        if (storyboard is not null)
        {
            storyboard.Completed -= OnCompleted;
            if (started)
                storyboard.Stop();
        }
        if (target is not null)
        {
            target.Loaded -= OnLoaded;
            target.Unloaded -= OnUnloaded;
            target.ClearValue(UIElement.OpacityProperty);
        }
        completed?.Invoke();
    }
}
