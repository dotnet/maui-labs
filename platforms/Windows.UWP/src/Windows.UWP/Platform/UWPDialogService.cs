using Microsoft.Maui.Controls.Internals;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using MauiPage = Microsoft.Maui.Controls.Page;
using XButton = global::Windows.UI.Xaml.Controls.Button;
using XFlowDirection = global::Windows.UI.Xaml.FlowDirection;
using XThickness = global::Windows.UI.Xaml.Thickness;

namespace Microsoft.Maui.Platforms.Windows.UWP;

/// <summary>Alerts, action sheets and prompts, shown with <see cref="ContentDialog"/>.</summary>
internal static class UWPDialogService
{
    static readonly DialogQueue Queue = new();
    static ContentDialog? _open;

    /// <returns>True if a dialog was open, which this cancels.</returns>
    public static bool Dismiss()
    {
        var dialog = Volatile.Read(ref _open);
        if (dialog is null)
            return false;
        dialog.Hide();
        return true;
    }

    public static void Alert(MauiPage sender, AlertArguments arguments) =>
        Show(sender, arguments.Result, dispatch =>
        {
            var dialog = Create(arguments.Title, Scroll(Text(arguments.Message)), arguments.Accept, arguments.Cancel);
            dialog.FlowDirection = Direction(arguments.FlowDirection);
            return ShowAsync(dialog, dispatch, result => result == ContentDialogResult.Primary);
        });

    public static void ActionSheet(MauiPage sender, ActionSheetArguments arguments) =>
        Show(sender, arguments.Result, dispatch =>
        {
            var options = new StackPanel { Spacing = 4 };
            var dialog = Create(arguments.Title, Scroll(options), null, arguments.Cancel);
            dialog.FlowDirection = Direction(arguments.FlowDirection);
            string? choice = null;

            foreach (var text in arguments.Buttons ?? Enumerable.Empty<string>())
                Add(text);
            if (Add(arguments.Destruction) is { } destructive)
                destructive.Foreground = new SolidColorBrush(global::Windows.UI.Colors.Red);

            return ShowAsync(dialog, dispatch, _ => (choice ?? arguments.Cancel)!);

            XButton? Add(string? text)
            {
                if (text is null)
                    return null;
                var button = new XButton { Content = text, HorizontalAlignment = global::Windows.UI.Xaml.HorizontalAlignment.Stretch };
                button.Click += (_, _) =>
                {
                    choice = text;
                    dialog.Hide();
                };
                options.Children.Add(button);
                return button;
            }
        });

    public static void Prompt(MauiPage sender, PromptArguments arguments) =>
        Show(sender, arguments.Result, dispatch =>
        {
            var input = new TextBox
            {
                Text = arguments.InitialValue ?? string.Empty,
                PlaceholderText = arguments.Placeholder ?? string.Empty,
                // Zero means unlimited.
                MaxLength = Math.Max(arguments.MaxLength, 0),
                InputScope = Scope(arguments.Keyboard),
            };
            var content = new StackPanel { Spacing = 12, Margin = new XThickness(0, 0, 0, 4) };
            content.Children.Add(Text(arguments.Message));
            content.Children.Add(input);

            var dialog = Create(arguments.Title, Scroll(content), arguments.Accept, arguments.Cancel);
            return ShowAsync(dialog, dispatch, result => (result == ContentDialogResult.Primary ? input.Text : null)!);
        });

    // MAUI may raise requests from the thread that called DisplayAlert.
    static void Show<T>(MauiPage sender, TaskCompletionSource<T> result, Func<Func<Action, bool>, Task<T>> show)
    {
        var dispatcher = sender.Dispatcher;
        bool Dispatch(Action action) => dispatcher.Dispatch(action);
        if (!dispatcher.IsDispatchRequired)
            _ = Queue.Enqueue(Dispatch, () => show(Dispatch), result);
        else if (!dispatcher.Dispatch(() => _ = Queue.Enqueue(Dispatch, () => show(Dispatch), result)))
            result.TrySetException(new InvalidOperationException("The dialog could not be dispatched to the UI thread."));
    }

    static Task<T> ShowAsync<T>(ContentDialog dialog, Func<Action, bool> dispatch, Func<ContentDialogResult, T> result)
    {
        Volatile.Write(ref _open, dialog);
        try
        {
            var operation = dialog.ShowAsync().AsTask();
            return operation.ContinueWith(task =>
            {
                Interlocked.CompareExchange(ref _open, null, dialog);
                return DialogQueue.DispatchAsync(dispatch, () => result(task.GetAwaiter().GetResult()));
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).Unwrap();
        }
        catch
        {
            Interlocked.CompareExchange(ref _open, null, dialog);
            throw;
        }
    }

    static ContentDialog Create(string? title, object content, string? accept, string? cancel) => new()
    {
        Title = title ?? string.Empty,
        Content = content,
        PrimaryButtonText = accept ?? string.Empty,
        CloseButtonText = cancel ?? string.Empty,
        DefaultButton = accept is null ? ContentDialogButton.Close : ContentDialogButton.Primary,
    };

    static TextBlock Text(string? text) => new() { Text = text ?? string.Empty, TextWrapping = TextWrapping.Wrap };

    static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = content,
        VerticalScrollBarVisibility = global::Windows.UI.Xaml.Controls.ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = global::Windows.UI.Xaml.Controls.ScrollBarVisibility.Disabled,
    };

    static XFlowDirection Direction(Microsoft.Maui.FlowDirection direction) =>
        direction == Microsoft.Maui.FlowDirection.RightToLeft ? XFlowDirection.RightToLeft : XFlowDirection.LeftToRight;

    static InputScope Scope(Microsoft.Maui.Keyboard? keyboard)
    {
        var value = keyboard == Microsoft.Maui.Keyboard.Numeric ? InputScopeNameValue.Number
            : keyboard == Microsoft.Maui.Keyboard.Telephone ? InputScopeNameValue.TelephoneNumber
            : keyboard == Microsoft.Maui.Keyboard.Email ? InputScopeNameValue.EmailSmtpAddress
            : keyboard == Microsoft.Maui.Keyboard.Url ? InputScopeNameValue.Url
            : InputScopeNameValue.Default;
        var scope = new InputScope();
        scope.Names.Add(new InputScopeName { NameValue = value });
        return scope;
    }
}
