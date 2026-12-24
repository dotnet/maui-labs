using System.Runtime.CompilerServices;
using AppKit;
using CoreAnimation;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MacOS.RuntimeTests.Scenarios.ToolbarEnablement;

static class Registration
{
    [ModuleInitializer]
    public static void Register() => ScenarioRegistry.Register(new("toolbar-enablement", 1,
        context => new ToolbarEnablementScenario().CreateDelegate(context), ExpectedAssertions: 9));
}

sealed class ToolbarEnablementScenario : MauiRuntimeScenario
{
    readonly ContentPage _page = new() { Title = "Toolbar enablement" };
    bool _canExecute;
    int _executions;
    Command _command = null!;

    public override Window CreateWindow(IActivationState? activationState)
    {
        _command = new Command(() => _executions++, () => _canExecute);
        _page.ToolbarItems.Add(new ToolbarItem
        {
            Text = "Icon", Command = _command,
            IconImageSource = new FontImageSource { Glyph = "■", Color = Colors.Magenta },
        });
        _page.ToolbarItems.Add(new ToolbarItem { Text = "Text", Command = _command });
        _page.ToolbarItems.Add(new ToolbarItem
        {
            Text = "More icon", Order = ToolbarItemOrder.Secondary, Command = _command,
            IconImageSource = new FontImageSource { Glyph = "■", Color = Colors.Magenta },
        });
        _page.ToolbarItems.Add(new ToolbarItem
        {
            Text = "More text", Order = ToolbarItemOrder.Secondary, Command = _command,
        });
        return new(_page) { Width = 700, Height = 400 };
    }

    public override async Task RunAsync(RuntimeTestContext context, Window window)
    {
        var nativeWindow = (NSWindow)window.Handler!.PlatformView!;
        nativeWindow.Appearance = NSAppearance.GetAppearance(NSAppearance.NameAqua);
        // The WindowServer renders inactive titlebars in grayscale, hiding the colored glyph.
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
        nativeWindow.MakeKeyAndOrderFront(null);
        await RuntimeTestContext.FlushMainQueueAsync();

        var toolbar = nativeWindow.Toolbar!;
        var icon = toolbar.Items.Single(item => item.Label == "Icon");
        var text = toolbar.Items.Single(item => item.Label == "Text");
        var more = toolbar.Items.OfType<NSMenuToolbarItem>().Single(item => item.Label == "More");
        var textButton = (NSButton)text.View!;

        async Task<ToolbarState> Capture(string state)
        {
            // Exercise the same explicit validation path the handler calls on property changes.
            toolbar.ValidateVisibleItems();
            await RuntimeTestContext.FlushMainQueueAsync();
            nativeWindow.DisplayIfNeeded();
            CATransaction.Flush();
            await Task.Delay(100);
            await RuntimeTestContext.FlushMainQueueAsync();
            var bitmap = context.CaptureWindowBitmap(nativeWindow, $"{state}.png");
            var scale = bitmap.Width / nativeWindow.Frame.Width;
            var content = nativeWindow.ContentLayoutRect;
            var height = (int)Math.Ceiling((nativeWindow.Frame.Height - content.Y - content.Height) * scale);
            bool MenuItemEnabled(string title) => more.Menu!.Items.Single(item => item.Title == title).Enabled;
            return new(icon.Enabled, text.Enabled, textButton.Enabled, MenuItemEnabled("More icon"), MenuItemEnabled("More text"),
                MagentaChroma(bitmap, height) / (scale * scale));
        }

        var initial = await Capture("disabled");
        var initialManaged = _page.ToolbarItems.All(item => !item.IsEnabled);
        InvokeItems();
        var disabledExecutions = _executions;
        _canExecute = true;
        _command.ChangeCanExecute();
        var enabled = await Capture("enabled");
        var enabledManaged = _page.ToolbarItems.All(item => item.IsEnabled);
        InvokeItems();
        var enabledExecutions = _executions;
        _canExecute = false;
        _command.ChangeCanExecute();
        var disabledAgain = await Capture("disabled-again");

        context.WriteJson("toolbar-states.json", new
        {
            initial, enabled, disabledAgain, initialManaged, enabledManaged, disabledExecutions, enabledExecutions,
        });
        context.Assert(initialManaged && enabledManaged, "CanExecuteChanged updates the managed toolbar items.");
        context.Assert(enabled.Chroma > 3_000, "The enabled magenta glyph is visible in the native titlebar.");
        if (initial.Icon && disabledAgain.Icon &&
            initial.Chroma >= enabled.Chroma * 0.9 && disabledAgain.Chroma >= enabled.Chroma * 0.9)
        {
            context.Assert(true, "AppKit reports the icon enabled and its glyph retains its color while the MAUI command is disabled.");
            context.BaselineFailure("toolbar-enablement.icon-not-dimmed",
                "BASELINE_TOOLBAR: the disabled toolbar icon is drawn like the enabled icon.");
            return;
        }
        context.Assert(!initial.Icon && !disabledAgain.Icon && enabled.Icon,
            "The native icon item reports the live enabled state, even after AppKit validation.");
        context.Assert(initial is { Text: false, TextButton: false } &&
            disabledAgain is { Text: false, TextButton: false } && enabled is { Text: true, TextButton: true },
            "The text toolbar button follows the command's enabled state.");
        context.Assert(initial is { MoreIcon: false, MoreText: false } &&
            disabledAgain is { MoreIcon: false, MoreText: false } && enabled is { MoreIcon: true, MoreText: true },
            "More follows the command's enabled state for text and icon items.");
        context.Assert(initial.Chroma < enabled.Chroma * 0.75 && disabledAgain.Chroma < enabled.Chroma * 0.75,
            "The rendered glyph dims on both the initial and subsequent disabled states.");
        context.Assert(disabledExecutions == 0, "Disabled toolbar and More actions do not run the command.");
        context.Assert(enabledExecutions == 4, "Each enabled toolbar and More action runs the command once.");
        context.Assert(more.Menu!.Items.Single(item => item.Title == "More icon").Image != null,
            "The overflow command still shows its icon when disabled.");
        context.Pass("live-command");

        void InvokeItems()
        {
            var app = NSApplication.SharedApplication;
            app.SendAction(icon.Action!, icon.Target, icon);
            textButton.PerformClick(textButton);
            foreach (var item in more.Menu!.Items)
                app.SendAction(item.Action!, item.Target, item);
        }
    }

    sealed record ToolbarState(bool Icon, bool Text, bool TextButton, bool MoreIcon, bool MoreText, double Chroma);

    static double MagentaChroma(RuntimeBitmap bitmap, int height)
    {
        double sum = 0;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var p = y * bitmap.BytesPerRow + x * bitmap.SamplesPerPixel;
            // Ignore neutral titlebar chrome; count the strength and area of the colored glyph.
            sum += Math.Max(0, Math.Min(bitmap.Pixels[p], bitmap.Pixels[p + 2]) - bitmap.Pixels[p + 1] - 25);
        }
        return sum;
    }
}
