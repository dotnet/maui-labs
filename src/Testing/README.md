# Microsoft.Maui.Testing

`Microsoft.Maui.Testing` runs Microsoft.Testing.Platform (MTP) tests inside native Android, iOS, and Mac Catalyst applications. It uses the same startup shape as a .NET MAUI app: a shared `MauiProgram.CreateMauiTestApp()` method plus thin platform lifecycle classes.

> [!WARNING]
> Microsoft.Maui.Testing is experimental. It requires the .NET 11 SDK and the .NET 11 Android, iOS, and Mac Catalyst workloads.

## Requirements

- .NET 11 SDK
- Android workload for Android tests
- iOS and Mac Catalyst workloads on macOS for Apple tests
- An Android device/emulator or Apple simulator/device when executing tests

Install the workloads:

```console
dotnet workload install maui
```

## Install the template

```console
dotnet new install Microsoft.Maui.Testing.Templates --prerelease
```

## Create a test project

```console
dotnet new mauitest -n MyApp.Tests
cd MyApp.Tests
```

The project targets `net11.0-android`, `net11.0-ios`, and `net11.0-maccatalyst`. MAUI Controls and MSTest are configured by default.

## Run tests

Select the target framework to run:

```console
dotnet test -f net11.0-android
```

Use `net11.0-ios` or `net11.0-maccatalyst` to run on an Apple platform.
When more than one compatible device is available, specify one explicitly:

```console
dotnet test -f net11.0-android --device <serial>
```

On iOS and Mac Catalyst, tests start once the first window scene is connected. If none connects within 30 seconds, the run fails. On Mac Catalyst, if macOS restores no window, `defaults write <ApplicationId> ApplePersistenceIgnoreState -bool YES` turns window restoration off.

The command builds and launches the native test application through MTP. Android reports live instrumentation status, and Apple platforms report test status to the application log. Each platform writes a TRX file under its application data `TestResults` directory.

For direct Android instrumentation launches, pass MTP arguments as a JSON string array in the `mtp-arguments` extra:

```console
adb shell am instrument -w -r \
  -e mtp-arguments '["--filter","FullyQualifiedName~Smoke"]' \
  com.companyname.myapptests/com.companyname.myapptests.TestInstrumentation
```

The Android SDK test host can use the same extra when forwarding `dotnet test` request arguments.

`dotnet run -f net11.0-android -- --filter FullyQualifiedName~Smoke` is also supported through the Android host's standard `args` instrumentation extra. The current .NET 11 preview Android `dotnet test` adapter does not yet forward its filter request to the on-device MTP process; use `dotnet run` or the explicit instrumentation extra when an on-device filter is required.

## Configure services

Register services in `MauiProgram.cs`:

```csharp
public static MauiTestApp CreateMauiTestApp()
{
    var builder = MauiTestApp.CreateBuilder();

    builder.Services.AddSingleton<WeatherService>();
    builder.ConfigureTestApplication(testApplication =>
        testApplication.AddMSTest(() => [typeof(MauiProgram).Assembly]));

    return builder.Build();
}
```

## Unhandled exceptions on Mac Catalyst

AppKit swallows a managed exception that reaches it, so the test host ends the app instead. The run fails, and the remaining tests don't run. This also ends the app when native code sits between the `throw` and your `catch`, for example `InvokeOnMainThread` called on the UI thread.

To keep the platform's behavior, which can let a failing run pass, add this to the project file:

```xml
<PropertyGroup Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'maccatalyst'">
  <MarshalManagedExceptionMode>throwobjectivecexception</MarshalManagedExceptionMode>
</PropertyGroup>
```

To do that for one test only, add a handler to `ObjCRuntime.Runtime.MarshalManagedException` that sets `ThrowObjectiveCException`, and remove it when the test ends.

## Switch to NUnit

These steps are for iOS and Mac Catalyst. They don't work on Android yet, so keep MSTest if you test there.

1. Replace the `MSTest.TestAdapter` and `MSTest.TestFramework` packages and implicit using. Keep the `Microsoft.Maui.Testing` reference:

```xml
<PropertyGroup>
  <!-- Keep the template's property: without it, Mac Catalyst runs no tests. -->
  <EnableMSTestRunner>true</EnableMSTestRunner>
  <EnableNUnitRunner>true</EnableNUnitRunner>
</PropertyGroup>

<ItemGroup>
  <PackageReference Include="NUnit" Version="5.1.0" />
  <PackageReference Include="NUnit3TestAdapter" Version="5.2.0" />
  <PackageReference Include="Microsoft.Testing.Extensions.VSTestBridge" Version="2.3.2" />
</ItemGroup>

<ItemGroup>
  <Using Include="NUnit.Framework" />
</ItemGroup>
```

2. Change the registration line in `MauiProgram.cs`:

```csharp
using NUnit.VisualStudio.TestAdapter.TestingPlatformAdapter;

builder.ConfigureTestApplication(testApplication =>
    testApplication.AddNUnit(() => [typeof(MauiProgram).Assembly]));
```

3. Change `[TestClass]`/`[TestMethod]` to NUnit's `[TestFixture]`/`[Test]` attributes and use NUnit assertions.

These versions were tested in Debug on Mac Catalyst and an iOS 27.2 simulator, with `Microsoft.Maui.Testing` 0.1.0-preview.19.26623.4. Keep these in mind before you update them:

- `NUnit3TestAdapter` 6.2.0 and 6.4.0 crash on Mac Catalyst and iOS ([nunit/nunit3-vs-adapter#1549](https://github.com/nunit/nunit3-vs-adapter/issues/1549)).
- Adapter 5.2.0 needs the `Microsoft.Testing.Extensions.VSTestBridge` reference. Without it, the run fails with a `TypeLoadException`.

## xUnit status

The current xUnit v3 MTP package validates desktop app-host properties that mobile SDKs intentionally override. `Microsoft.Maui.Testing` does not patch xUnit's build targets, so xUnit mobile support remains unavailable until that validation supports Android, iOS, and Mac Catalyst.

## Project structure

```text
MyApp.Tests/
├── MauiProgram.cs
├── Test1.cs
├── Platforms/
│   ├── Android/TestInstrumentation.cs
│   ├── iOS/AppDelegate.cs
│   └── MacCatalyst/AppDelegate.cs
└── MyApp.Tests.csproj
```

`MauiTestInstrumentation` owns Android test execution and instrumentation result bundles. `MauiTestAppDelegate` owns the Apple lifecycle and logs test status. The generated platform classes only forward `CreateMauiTestApp()` to `MauiProgram`.

## Build this product

```console
cd src/Testing
dotnet build Microsoft.Maui.Testing/Microsoft.Maui.Testing.csproj
dotnet test --project Microsoft.Maui.Testing.Tests/Microsoft.Maui.Testing.Tests.csproj
dotnet pack Microsoft.Maui.Testing/Microsoft.Maui.Testing.csproj
dotnet pack templates/Microsoft.Maui.Testing.Templates.csproj
```

The official Windows pipeline installs the .NET 11 SDK and its workloads in the
repo-local `.dotnet` directory. Arcade bootstraps the root .NET 11 SDK into that
same installation, so its `dotnet` host can resolve the SDK required by
`src/Testing/global.json`. Before building, it runs
`InstallAndroidDependencies` for `net11.0-android` to provision the Android SDK
platform required by that workload.
