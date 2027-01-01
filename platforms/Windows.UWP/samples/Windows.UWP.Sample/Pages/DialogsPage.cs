using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace UwpSample.Pages;

public sealed class DialogsPage : ContentPage
{
    public DialogsPage()
    {
        Title = "Dialogs and animation";
        var status = new Label { Text = "Choose an action" };
        var alert = new Button { Text = "Show an alert" };
        alert.Clicked += async (_, _) =>
            status.Text = $"Alert returned {await DisplayAlertAsync("Alert", "Accept or cancel?", "Accept", "Cancel")}";
        var actionSheet = new Button { Text = "Show an action sheet" };
        actionSheet.Clicked += async (_, _) =>
            status.Text = $"Action sheet returned {await DisplayActionSheetAsync("Pick one", "Cancel", "Delete", "Copy", "Share")}";
        var prompt = new Button { Text = "Show a prompt" };
        prompt.Clicked += async (_, _) =>
            status.Text = $"Prompt returned {await DisplayPromptAsync("Prompt", "Enter a number", keyboard: Keyboard.Numeric) ?? "nothing"}";
        var animation = new Button { Text = "Animate this button" };
        animation.Clicked += async (_, _) =>
        {
            await animation.TranslateToAsync(40, 0, 300);
            await animation.RotateToAsync(15, 200);
            await animation.FadeToAsync(0.5, 200);
            await animation.FadeToAsync(1, 200);
            await Task.WhenAll(animation.TranslateToAsync(0, 0, 300), animation.RotateToAsync(0, 300));
        };
        Content = SamplePageLayout.Scroll(status, alert, actionSheet, prompt, animation);
    }
}
