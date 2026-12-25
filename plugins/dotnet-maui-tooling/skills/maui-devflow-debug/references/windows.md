# DevFlow on Windows (WinUI)

## Launch

The MAUI template builds Windows apps unpackaged (`WindowsPackageType=None`).
Build and run the Windows target from a background shell, because the launch can
stay attached to the app:

```powershell
dotnet build -f net11.0-windows10.0.19041.0 -t:Run
```

Check the project's exact Windows TFM first (`grep -i TargetFramework *.csproj`).
For a packaged (MSIX) app, deploy and start it from Visual Studio or with the
packaging tools; DevFlow connects the same way once the app runs.

## Connect

- Windows apps reach the agent over localhost. No port forwarding is needed.
- The agent reports its platform as `WinUI`. The platform filter is a
  case-insensitive substring match against that name, so `Windows` doesn't
  match:

  ```powershell
  maui devflow wait --wait-platform WinUI
  ```
- If no agent appears, check that the app is still running, then the firewall,
  then `maui devflow diagnose`. See `connectivity.md`.

## Differences to expect

- **Screenshots (Observed):** DevFlow captures the window content without the
  title bar, and the Mica backdrop renders black. Judge chrome and backdrop from
  a desktop screenshot, not from DevFlow.
- **Device idiom:** `DeviceInfo.Idiom` can be `Unknown` on server and CI images
  (Windows Server device family) and `Tablet` in tablet mode. Don't use it to
  decide desktop behavior in tests.
- **Web views:** WebView2 starts slowly on a cold start. Leaving a page while
  a `WebView`, `HybridWebView` or `BlazorWebView` is still initializing can crash
  the app (see `maui-pitfalls`). When crawling pages automatically, wait for the
  web content before navigating away.
- **CI runners:** Windows CI images have no interactive user session by default.
  Start the app in the job (not as a service), and capture `maui devflow logs`
  on failure.
