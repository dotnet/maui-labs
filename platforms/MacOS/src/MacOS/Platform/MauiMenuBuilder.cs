using AppKit;
using Foundation;
using Microsoft.Maui.Controls;
using ObjCRuntime;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

internal static class MauiMenuBuilder
{
    internal static NSMenu Create(string? title, IEnumerable<IMenuElement> elements,
        Action<object>? observe = null)
    {
        var menu = new NSMenu(title ?? string.Empty);
        AddItems(menu, elements, observe);
        return menu;
    }

    internal static void AddItems(NSMenu menu, IEnumerable<IMenuElement> elements,
        Action<object>? observe = null)
    {
        menu.AutoEnablesItems = false;
        foreach (var element in elements)
        {
            switch (element)
            {
                case MenuFlyoutSeparator:
                    menu.AddItem(NSMenuItem.SeparatorItem);
                    break;
                case MenuFlyoutSubItem subItem:
                    observe?.Invoke(subItem);
                    menu.AddItem(new NSMenuItem(subItem.Text ?? string.Empty)
                    {
                        Enabled = subItem.IsEnabled,
                        Image = GetImage(subItem.IconImageSource),
                        Submenu = Create(subItem.Text, subItem, observe),
                    });
                    break;
                case MenuFlyoutItem item:
                    observe?.Invoke(item);
                    observe?.Invoke(item.KeyboardAccelerators);
                    var accelerator = item.KeyboardAccelerators.FirstOrDefault();
                    var target = new MenuTarget(item);
                    var native = new NSMenuItem(item.Text ?? string.Empty,
                        new Selector("menuItemClicked:"),
                        accelerator?.Key?.ToLowerInvariant() ?? string.Empty)
                    {
                        Target = target,
                        RepresentedObject = target,
                        Enabled = item.IsEnabled,
                        Image = GetImage(item.IconImageSource),
                        KeyEquivalentModifierMask = accelerator is null ? 0 : GetModifiers(accelerator.Modifiers),
                    };
                    menu.AddItem(native);
                    break;
            }
        }
    }

    static NSImage? GetImage(ImageSource? source)
    {
        if (source is FontImageSource font)
            return FontImageSourceHelper.CreateImage(font, Application.Current?.Handler?.MauiContext,
                16, template: true);
        if (source is FileImageSource { File: { Length: > 0 } file })
        {
            var image = NSImage.GetSystemSymbol(file, null)
                ?? Handlers.ImageHandler.FindBundleImage(file);
            return image;
        }
        return null;
    }

    static NSEventModifierMask GetModifiers(KeyboardAcceleratorModifiers modifiers)
    {
        NSEventModifierMask mask = 0;
        if (modifiers.HasFlag(KeyboardAcceleratorModifiers.Cmd))
            mask |= NSEventModifierMask.CommandKeyMask;
        if (modifiers.HasFlag(KeyboardAcceleratorModifiers.Ctrl))
            mask |= NSEventModifierMask.ControlKeyMask;
        if (modifiers.HasFlag(KeyboardAcceleratorModifiers.Shift))
            mask |= NSEventModifierMask.ShiftKeyMask;
        if (modifiers.HasFlag(KeyboardAcceleratorModifiers.Alt))
            mask |= NSEventModifierMask.AlternateKeyMask;
        return mask;
    }

    sealed class MenuTarget(MenuFlyoutItem item) : NSObject
    {
        [Export("menuItemClicked:")]
        public void Clicked(NSObject sender)
        {
            if (item.IsEnabled)
                ((IMenuElement)item).Clicked();
        }
    }
}
