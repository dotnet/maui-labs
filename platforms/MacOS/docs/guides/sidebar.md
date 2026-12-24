# Sidebar Navigation

Build native macOS sidebar navigation using `NSSplitViewController` with behind-window vibrancy, SF Symbol icons, and structured source-list groups.

## Setup

There are two sidebar implementations: **Shell sidebar** and **FlyoutPage sidebar**. Both use `NSSplitViewController` with `NSOutlineView` source-list styling.

### Shell Sidebar

Enable the native sidebar on a `Shell`:

```csharp
// Locked keeps the sidebar open; with the default Flyout it starts collapsed (see Collapsing the Sidebar).
var shell = new Shell { FlyoutBehavior = FlyoutBehavior.Locked };
MacOSShell.SetUseNativeSidebar(shell, true);
```

`UseNativeSidebar` is an opt-in flag. When `true`, the `ShellHandler` creates an `NSOutlineView` with source-list styling and behind-window vibrancy. When `false` (default), the Shell uses a standard MAUI flyout layout.

### FlyoutPage Sidebar

For `FlyoutPage`, you must **register the handler** and **opt in** to the native sidebar:

```csharp
// MauiProgram.cs — register the handler (required)
builder.ConfigureMauiHandlers(handlers =>
{
    handlers.AddHandler<FlyoutPage, NativeSidebarFlyoutPageHandler>();
});
```

```csharp
// Page code — opt in to NSSplitViewController sidebar (required)
var flyoutPage = new FlyoutPage();
MacOSFlyoutPage.SetUseNativeSidebar(flyoutPage, true);
```

> **Important:** Both steps are required for `FlyoutPage`:
> - **Handler registration** replaces the default `FlyoutPageHandler` with `NativeSidebarFlyoutPageHandler`
> - **`UseNativeSidebar = true`** opts the specific `FlyoutPage` instance into `NSSplitViewController` with sidebar vibrancy and traffic lights inside the sidebar
> - Without `UseNativeSidebar`, the handler uses a plain `NSSplitView` without source-list styling

The sidebar renders `ShellItem` and `ShellSection` entries in an `NSOutlineView` source list. Sections with multiple `ShellContent` children appear as expandable groups.

### SF Symbol Icons

Assign SF Symbol names to shell items for native icons:

```csharp
var section = new ShellSection { Title = "Settings" };
MacOSShell.SetSystemImage(section, "gear");
```

Works on `ShellItem`, `ShellSection`, and `ShellContent`.

### Sidebar Resizing

By default the sidebar can be resized by dragging. To lock it:

```csharp
MacOSShell.SetIsSidebarResizable(shell, false);
```

### Sidebar Background

By default the Shell sidebar shows the system sidebar material. Setting `Shell.FlyoutBackgroundColor`, or a
`Shell.FlyoutBackground` brush (which wins, as on other platforms), paints the whole sidebar column instead,
including the strip under the traffic lights. Colors bound with `DynamicResource` or `AppThemeBinding` follow
theme changes; clearing both brings the material back. A translucent color tints the material. MAUI gives every
Shell a white (dark theme: black) `FlyoutBackgroundColor` by default; that color keeps the material too, so use a
`SolidColorBrush` as `FlyoutBackground` for an opaque white or black sidebar.

```csharp
shell.SetDynamicResource(Shell.FlyoutBackgroundColorProperty, "SidebarColor");
```

### Collapsing the Sidebar

`Shell.FlyoutBehavior` decides whether the sidebar can be collapsed, as on iOS and Mac Catalyst:

| `FlyoutBehavior` | Sidebar | Toggle button and menu command |
|------------------|---------|--------------------------------|
| `Flyout` (default) | Open while `FlyoutIsPresented` is `true`, collapsed otherwise | Yes |
| `Locked` | Always open, cannot be collapsed | No |
| `Disabled` | Hidden | No |

```csharp
shell.FlyoutBehavior = FlyoutBehavior.Flyout;
shell.FlyoutIsPresented = true;  // open the sidebar; false collapses it
```

With `Flyout`, the window toolbar leads with AppKit's standard toggle-sidebar button, which stays
beside the traffic lights while the sidebar is collapsed, and the View menu gains Show Sidebar /
Hide Sidebar (⌃⌘S). Your own `View` menu keeps its items after the command; without one, a View
menu is added after Edit (unless `IncludeDefaultViewMenu` or `IncludeDefaultMenus` is `false`). Collapsing or reopening the
sidebar with the button, the menu command or by dragging the divider closed updates
`FlyoutIsPresented`, so a binding to it stays two-way. `FlyoutBehavior` can change at any time, and a
`Shell.FlyoutBehavior` set on the displayed page overrides the Shell's, as on other platforms. As on iOS
and Mac Catalyst, switching to `Locked` sets `FlyoutIsPresented` to `true` and switching to `Disabled`
sets it to `false`, so a later switch back to `Flyout` keeps that state. A page that overrides the
behavior only borrows the sidebar: whether it was open before (or a `FlyoutIsPresented` the app set during the
override) comes back when the override ends, unless the Shell's own behavior became `Locked` or `Disabled` meanwhile. While the
behavior is `Locked` or `Disabled`, setting `FlyoutIsPresented` from code is written back to that value, so a
binding to it always matches the screen.

Because `FlyoutIsPresented` defaults to `false`, a `Flyout` Shell starts with the sidebar collapsed.
Use `Locked` for a sidebar that is always open. To place the toggle yourself, add
`MacOSToolbarLayoutItem.ToggleSidebar` to an explicit toolbar layout; the automatic one is then omitted,
and a `Locked` or `Disabled` Shell hides yours too.

The menu command acts on the key window's sidebar, or on the window that owns the key window (a sheet's
or child window's parent), or on the main window, so a key utility panel doesn't redirect it to another
window. It is disabled when none of them has a `Flyout` Shell.

### Sidebar Width

Set the sidebar width via `Shell.FlyoutWidth`:

```csharp
shell.FlyoutWidth = 280;
```

The default width is 300px. The minimum is 150px and maximum is 400px; a resizable sidebar keeps
`FlyoutWidth` within that range. A width set while a `Flyout` sidebar is collapsed applies when it reopens
(the toggle then reopens it without animating); a width the user dragged to is kept otherwise. A sidebar that
isn't resizable (`IsSidebarResizable` is `false`) follows `FlyoutWidth` changes at runtime, open or collapsed.

## FlyoutPage Sidebar

`FlyoutPage` can also use the native sidebar appearance:

```csharp
var flyoutPage = new FlyoutPage();
MacOSFlyoutPage.SetUseNativeSidebar(flyoutPage, true);
```

### Structured Sidebar Items

Provide structured items with groups, icons, and hierarchy:

```csharp
var items = new List<MacOSSidebarItem>
{
    new MacOSSidebarItem
    {
        Title = "Library",
        Children = new List<MacOSSidebarItem>
        {
            new MacOSSidebarItem { Title = "Music", SystemImage = "music.note" },
            new MacOSSidebarItem { Title = "Movies", SystemImage = "film" },
            new MacOSSidebarItem { Title = "Podcasts", SystemImage = "mic" },
        }
    },
    new MacOSSidebarItem
    {
        Title = "Playlists",
        Children = new List<MacOSSidebarItem>
        {
            new MacOSSidebarItem { Title = "Favorites", SystemImage = "heart" },
            new MacOSSidebarItem { Title = "Recently Added", SystemImage = "clock" },
        }
    }
};

MacOSFlyoutPage.SetSidebarItems(flyoutPage, items);
```

Items with `Children` become group headers (non-selectable, bold uppercase text). Leaf items are selectable rows.

### Selection Handling

```csharp
MacOSFlyoutPage.SetSidebarSelectionChanged(flyoutPage, item =>
{
    Console.WriteLine($"Selected: {item.Title}");
    // Navigate to the appropriate detail page
    flyoutPage.Detail = new NavigationPage(GetPageForItem(item));
});
```

### Programmatic Selection

```csharp
MacOSFlyoutPage.SetSelectedItem(flyoutPage, items[0].Children[1]);
```

> **Note:** Programmatic selection via `SetSelectedItem` or `SelectSidebarItem` does **not** trigger the `SidebarSelectionChanged` callback. This is intentional — it prevents infinite loops when you update the detail page in the selection callback, which would otherwise re-trigger the callback. If you need to respond to programmatic selections, update your UI directly after calling `SetSelectedItem`.

## MacOSSidebarItem

| Property | Type | Description |
|----------|------|-------------|
| `Title` | `string` | Display text |
| `SystemImage` | `string?` | SF Symbol name for the icon |
| `Icon` | `ImageSource?` | Custom icon image |
| `Children` | `List<MacOSSidebarItem>?` | Child items (makes this a group header) |
| `Tag` | `string?` | Identifier for programmatic lookup |
| `IsGroup` | `bool` | Read-only; `true` when `Children` is non-empty |

## API Reference

### MacOSShell (Attached Properties)

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `UseNativeSidebar` | `bool` | `false` | Use `NSSplitViewController` for sidebar |
| `SystemImage` | `string?` | `null` | SF Symbol name for sidebar icon |
| `IsSidebarResizable` | `bool` | `true` | Allow user to resize sidebar |

### MacOSFlyoutPage (Attached Properties)

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `UseNativeSidebar` | `bool` | `false` | Use `NSSplitViewController` for sidebar |
| `SidebarItems` | `IList<MacOSSidebarItem>?` | `null` | Structured sidebar items |
| `SidebarSelectionChanged` | `Action<MacOSSidebarItem>?` | `null` | Selection callback |
| `SelectedItem` | `MacOSSidebarItem?` | `null` | Currently selected item |
