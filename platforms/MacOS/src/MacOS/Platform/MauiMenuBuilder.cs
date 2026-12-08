using AppKit;
using Foundation;
using Microsoft.Maui.Controls;
using ObjCRuntime;

namespace Microsoft.Maui.Platforms.MacOS.Platform;

internal static class MauiMenuBuilder
{
    internal static NSMenu Create(string? title, IEnumerable<IMenuElement> elements)
    {
        var menu = new NSMenu(title ?? string.Empty);
        AddItems(menu, elements);
        return menu;
    }

    internal static bool IsMauiItem(NSMenuItem item) => item.RepresentedObject is MenuTarget;

    internal static void AddItems(NSMenu menu, IEnumerable<IMenuElement> elements)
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
                    menu.AddItem(new NSMenuItem(subItem.Text ?? string.Empty)
                    {
                        Enabled = subItem.IsEnabled,
                        Image = CreateImage(subItem.IconImageSource, 16),
                        Submenu = Create(subItem.Text, subItem),
                    });
                    break;
                case MenuFlyoutItem item:
                    var accelerator = item.KeyboardAccelerators.FirstOrDefault();
                    var target = new MenuTarget(item);
                    var native = new NSMenuItem(item.Text ?? string.Empty,
                        new Selector("menuItemClicked:"),
                        accelerator?.Key?.ToLowerInvariant() ?? string.Empty)
                    {
                        Target = target,
                        RepresentedObject = target,
                        Enabled = IsEffectivelyEnabled(item),
                        Image = CreateImage(item.IconImageSource, 16),
                        KeyEquivalentModifierMask = accelerator is null ? 0 : GetModifiers(accelerator.Modifiers),
                    };
                    menu.AddItem(native);
                    break;
            }
        }
    }

    // Uncolored font icons are templates so AppKit tints them for the menu's appearance and highlight.
    internal static NSImage? CreateImage(ImageSource? source, double fontIconSize, IMauiContext? mauiContext = null)
    {
        if (source is FontImageSource font)
            return FontImageSourceHelper.CreateImage(font, mauiContext ?? Application.Current?.Handler?.MauiContext,
                fontIconSize, template: font.Color is null);
        if (source is FileImageSource { File: { Length: > 0 } file })
        {
            var image = NSImage.GetSystemSymbol(file, null)
                ?? Handlers.ImageHandler.FindBundleImage(file);
            return image;
        }
        return null;
    }

    // A disabled MenuBarItem or MenuFlyoutSubItem disables its descendants, even when AppKit
    // validates them individually inside a merged menu.
    static bool IsEffectivelyEnabled(MenuFlyoutItem item)
    {
        if (!item.IsEnabled)
            return false;
        for (var parent = item.Parent; parent != null; parent = parent.Parent)
        {
            if (parent is MenuFlyoutSubItem { IsEnabled: false } or MenuBarItem { IsEnabled: false })
                return false;
            if (parent is not (MenuFlyoutSubItem or MenuBarItem))
                break;
        }
        return true;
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
        // Merged Edit/Window menus auto-enable their items; keep MAUI's enabled state authoritative.
        [Export("validateMenuItem:")]
        public bool ValidateMenuItem(NSMenuItem menuItem) => IsEffectivelyEnabled(item);

        [Export("menuItemClicked:")]
        public void Clicked(NSObject sender)
        {
            if (IsEffectivelyEnabled(item))
                ((IMenuElement)item).Clicked();
        }
    }
}
