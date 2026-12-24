# Controls & Platform Notes

Platform-specific control behaviors, custom controls, and macOS-specific features.

## App Icons

The `MauiIcon` build item is automatically converted to a macOS `.icns` file at build time. No manual icon generation is needed.

```xml
<MauiIcon Include="..\MyApp\Resources\AppIcon\appicon.svg"
          ForegroundFile="..\MyApp\Resources\AppIcon\appiconfg.svg"
          ForegroundScale="0.65"
          Color="#512BD4" />
```

The icon is composed like Resizetizer composes it for the other platforms: `Color` fills the canvas, the `MauiIcon` file is the
background and `ForegroundFile` is drawn on top, scaled by `ForegroundScale`. A `MauiIcon` without a `ForegroundFile` is the
whole icon. Resizetizer renders a 1024×1024 master image and `sips` and `iconutil` build all required sizes from it:

| Size | File |
|------|------|
| 16×16 | `icon_16x16.png` |
| 32×32 | `icon_16x16@2x.png`, `icon_32x32.png` |
| 64×64 | `icon_32x32@2x.png` |
| 128×128 | `icon_128x128.png` |
| 256×256 | `icon_128x128@2x.png`, `icon_256x256.png` |
| 512×512 | `icon_256x256@2x.png`, `icon_512x512.png` |
| 1024×1024 | `icon_512x512@2x.png` |

The 1024×1024 master is the same artwork Resizetizer renders for a Mac Catalyst app icon: it fills the canvas, with no inset or
mask (Mac Catalyst leaves that to the system). Draw the shape and margins you want into the icon files.

Composing needs MAUI's Resizetizer (`UseMaui`). Without it the icon file is scaled as is: a `MauiIcon` with a
`ForegroundFile` or `Color` fails the build with `MAUIAPPKIT003`, since the icon would lose a layer, and `TintColor`,
`BaseSize` and `ForegroundScale` are ignored with warning `MAUIAPPKIT004`.

The `CFBundleIconFile` entry is automatically injected into `Info.plist`.

## WebView files

`WebView` loads local files from the app package, the bundle's `Contents/Resources` folder where `MauiAsset` files go:

- A relative `Source` such as `webapp/index.html`, or a `file:` URL inside the package, loads with its query and fragment.
  The page can load the package's other files (style sheets, images, scripts, linked pages).
- A path is resolved with symbolic links and `..` followed, and has to stay inside the package. A `file:` URL elsewhere,
  for example in `FileSystem.CacheDirectory` or `FileSystem.AppDataDirectory`, reports `Navigated` with
  `WebNavigationResult.Failure` unless its directory was added as a read access directory (see below). WebKit gives a
  page read access to at least the folder of its file, so loading any file would expose the files next to it.
- An `HtmlWebViewSource` without a `BaseUrl` resolves relative links against the package, the macOS counterpart of the
  bundle root MAUI's iOS WebView uses. A relative `BaseUrl` must resolve inside the package, and a `file:` `BaseUrl` inside
  the package or a read access directory; otherwise the page is based at `about:blank`.

### Loading files from other directories

To show HTML the app writes at run time, write it to a directory of the app's own and add that directory in
`MauiProgram.cs`:

```csharp
var web = Path.Combine(FileSystem.CacheDirectory, "MyApp", "web");
builder.ConfigureMacOSWebView(options => options.AddReadAccessDirectory(web));
```

```csharp
Directory.CreateDirectory(web);
File.WriteAllText(Path.Combine(web, "report.html"), html);
webView.Source = new Uri(Path.Combine(web, "report.html")).AbsoluteUri;
```

- An absolute `file:` URL to a file inside the directory, or a subfolder, loads with read access to the **whole
  directory**: the page can load every file in it, so keep only content the app trusts there, and use separate
  directories for content that must not see each other. Files outside it still fail, also through a symbolic link.
- `ConfigureMacOSWebView` calls add to each other, and the directories are fixed once the app is built. The directory
  does not need to exist yet; it is resolved again, following symbolic links, each time a page loads.
  `ConfigureMacOSWebView` throws `InvalidOperationException` if `MacOSWebViewOptions` is registered in the services by
  type or factory, since the WebView would then not use the configured options.
- `AddReadAccessDirectory` throws `ArgumentException` for a relative path, or for a folder shared with other apps or
  users: the file system root, `/Applications`, `/Library`, `/Users/Shared`, `/Volumes`, the home folder, `~/Library`,
  the Caches or Application Support folder, the temporary folders, or any folder that contains one of them, however it
  is spelled (through a symbolic link or the `/System/Volumes/Data` firmlink path). A folder of the app's own inside one
  of them, such as `/Volumes/Backup/MyApp`, is accepted.
  Outside the App Sandbox, `FileSystem.CacheDirectory` is `~/Library/Caches` and `FileSystem.AppDataDirectory` is
  `~/Library`, which other apps share, so add a folder of your own inside them. A directory whose symbolic link is later
  pointed at one of these folders is ignored.
- Relative `Source` paths still only resolve in the package.
- An `HtmlWebViewSource` with a `BaseUrl` in a read access directory keeps it as its base, but the page is not given read
  access to the directory, so its relative style sheets, images and scripts do not load. Write the HTML to a file in
  the directory and load that file instead.
- WebKit hands a page's read access on to the next `file:` page that brings none of its own, and its history items
  record it. So while the app has read access directories, an `HtmlWebViewSource` with a `file:` base (including the
  default package base) is loaded after a blank page of the backend's own, kept in a `Microsoft.Maui.Platforms.MacOS.WebView`
  folder of the app's Caches. The blank page drops any access to a read access directory, so markup shown after a page
  from one, or reached again through back and forward, cannot read it. Back and forward pass over the blank page,
  `CanGoBack` and `CanGoForward` ignore it, and `Navigating` and `Navigated` are not raised for it.

MAUI's iOS and Mac Catalyst WebView load an absolute `file:` URL with `WKWebView.LoadRequest`, which lets the page read
any file the app can; in a sandboxed iOS app that is the app's container, but in a macOS app outside the App Sandbox it
is the user's files. This backend never does that, hence the explicit list.

> [!IMPORTANT]
> A page from an `HtmlWebViewSource` without a `BaseUrl` is not isolated: it has a `file:` origin in the package. WebKit
> gives every `file:` URL its own origin, so the page's script cannot read package files with `fetch`,
> `XMLHttpRequest` or a frame. It can still load any package file as a style sheet, image or script (a script runs in
> the page, exposing what it defines), tell which files exist, and send what it learns to a server. For untrusted
> markup, such as email bodies or HTML from a server, set `BaseUrl = "about:blank"`: the page then cannot load package
> files, by relative or absolute URL. Don't ship secrets in the app package either way.

## Modal Pages

Modal pages are presented as sheet-style overlays with:

- Semi-transparent backdrop (40% black)
- `NSVisualEffectView` with `WindowBackground` material for vibrancy
- 20px inset from safe area edges
- 10pt rounded corners
- Automatic light/dark mode adaptation

```csharp
await Navigation.PushModalAsync(new MyModalPage());
await Navigation.PopModalAsync();
```

Multiple modals can be stacked — each new modal overlays the previous one.

## MapView

A custom `MapView` control wrapping `MKMapView`:

```csharp
using Microsoft.Maui.Platforms.MacOS.Controls;

var map = new MapView
{
    Latitude = 47.6062,
    Longitude = -122.3321,
    LatitudeDelta = 0.05,
    LongitudeDelta = 0.05,
    MapType = MapType.Standard,
    IsScrollEnabled = true,
    IsZoomEnabled = true,
    IsShowingUser = true,
};

// Add overlays
map.Pins.Add(new MapPin { Latitude = 47.6062, Longitude = -122.3321, Title = "Seattle" });
map.Circles.Add(new MapCircle { Center = new Location(47.6, -122.3), Radius = 500 });
map.Polylines.Add(new MapPolyline { Points = { ... } });
map.Polygons.Add(new MapPolygon { Points = { ... } });
```

### MapType Values

| Value | Description |
|-------|-------------|
| `Standard` | Street map |
| `Satellite` | Satellite imagery |
| `Hybrid` | Streets overlaid on satellite |

## Gesture Recognizers

All MAUI gesture recognizers are supported via `NSGestureRecognizer` wrappers:

| MAUI Gesture | macOS Implementation |
|-------------|---------------------|
| `TapGestureRecognizer` | `NSClickGestureRecognizer` with configurable tap count |
| `PanGestureRecognizer` | `NSPanGestureRecognizer` with velocity tracking |
| `SwipeGestureRecognizer` | Custom four-direction swipe detection |
| `PinchGestureRecognizer` | `NSMagnificationGestureRecognizer` |
| `PointerGestureRecognizer` | `NSTrackingArea` for enter/exit/move events |

## Coordinate System

macOS AppKit uses a bottom-left origin coordinate system, but the platform automatically handles the conversion:

- All `NSView` subclasses used by the platform override `IsFlipped = true` to use MAUI's top-left origin
- Layout and hit-testing work with MAUI coordinates — no manual conversion needed

## Multi-Window Support

The platform supports `Application.OpenWindow()` for creating multiple windows:

```csharp
Application.Current.OpenWindow(new Window(new SecondPage()));
```

Each window gets its own toolbar state, title, and lifecycle events.

## Fonts

- Default system font: SF Pro Display (13pt)
- Custom fonts registered via `MauiFont` are loaded with `CTFontManager`
- Font weight mapping supports Bold and Light traits

```csharp
builder.ConfigureFonts(fonts =>
{
    fonts.AddFont("MyFont-Regular.ttf", "MyFont");
    fonts.AddFont("MyFont-Bold.ttf", "MyFontBold");
});
```

## Text Input

- `Entry` maps to `NSTextField`
- `Editor` maps to `NSTextView` in an `NSScrollView`
- `SearchBar` maps to `NSSearchField`

All support standard macOS text editing behaviors (spell check, auto-correct, Services menu).

## Dispatcher & Threading

The platform provides a main-thread dispatcher using `DispatchQueue.MainQueue`.
MAUI 11 and the default MAUI 10.0.110 compatibility package bridge that
dispatcher to `Microsoft.Maui.ApplicationModel.MainThread`, so the standard
`MainThread` APIs work on AppKit.

```csharp
// Use Dispatcher when a BindableObject or View is already available
Dispatcher.Dispatch(() =>
{
    myLabel.Text = "Updated";
});

// Or resolve IDispatcher from DI
var dispatcher = serviceProvider.GetRequiredService<IDispatcher>();
dispatcher.Dispatch(() => { /* UI work */ });

// ✅ Correct — use MainThreadHelper from Essentials package
MainThreadHelper.BeginInvokeOnMainThread(() => { /* UI work */ });

// ❌ Throws NotImplementedInReferenceAssemblyException
// MainThread.BeginInvokeOnMainThread(() => { });
```

The `MainThreadHelper` class in `Microsoft.Maui.Platforms.MacOS.Essentials` provides a familiar static API as an alternative:

```csharp
using Microsoft.Maui.Platforms.MacOS.Essentials;

if (!MainThreadHelper.IsMainThread)
    MainThreadHelper.BeginInvokeOnMainThread(UpdateUI);
```

Animation tickers use `NSTimer` for smooth AppKit-thread animation timing.
