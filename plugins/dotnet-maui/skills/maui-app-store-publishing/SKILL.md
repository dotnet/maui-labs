---
name: maui-app-store-publishing
description: >-
  Publish .NET MAUI apps to the App Store, Mac App Store, Google Play and Microsoft Store, and automate uploads in CI. USE FOR: signing assets per store, `dotnet publish` for ipa/pkg/aab/msix, Mac Catalyst App Store checklist (Mac vs Mac Catalyst provisioning profile, `.pkg` installer signing, sandbox entitlements, `_AppBundleName`), TestFlight Mac build quitting at launch with "security policy does not allow @ path expansion", ITMS-90331 bundle name starting with a dot, App Store Connect API key uploads with `xcrun altool`, Android AAB signing, MSIX. DO NOT USE FOR: framework upgrade notes (use maui-release-notes), project layout and assets (use maui-project-structure / maui-app-assets-lifecycle), Xcode 27 lifecycle migration (use maui-xcode27-migration).
---

# Publishing MAUI Apps to the Stores

Use this skill when a MAUI app is ready to ship, or when a store build behaves
differently from a local build. Store builds fail in ways that local Debug runs
never show: signing identities, provisioning profile types, entitlements, and
bundle naming are only checked at upload or at first launch from the store.

## Workflow

1. List the target stores and gather signing assets for each (table below).
   Never commit certificates, keystores, passwords or API keys; keep them in
   the CI secret store or the developer's keychain.
2. Set app identity once in the project: `ApplicationId`, `ApplicationTitle`,
   `ApplicationDisplayVersion`, `ApplicationVersion`. Increase
   `ApplicationVersion` (the build number) on every upload.
3. Publish a Release build per platform with explicit signing properties.
4. **Install the store build the way users will** (TestFlight, Play internal
   testing, the MSIX) and launch it. Uploading successfully doesn't mean the
   app starts.
5. Automate the upload in CI only after a manual upload has worked once.

## Signing assets

| Store | Needed |
|---|---|
| App Store (iOS) | Apple Distribution certificate, App Store provisioning profile (type iOS), App Store Connect API key for uploads |
| Mac App Store (Mac Catalyst) | Apple Distribution (or "3rd Party Mac Developer Application") certificate, **Mac Installer Distribution** certificate for the `.pkg`, App Store provisioning profile created for the **Mac** platform, API key |
| Google Play | Upload keystore (`.jks`/`.keystore`) and alias; Play App Signing enabled in the console |
| Microsoft Store | Store association (publisher identity from Partner Center); MSIX packaging |

## iOS

```bash
dotnet publish -f net11.0-ios -c Release \
  -p:ArchiveOnBuild=true \
  -p:CodesignKey="Apple Distribution: <Team Name> (<TEAMID>)" \
  -p:CodesignProvision="<profile name>"
```

The `.ipa` is in the publish directory (`bin/Release/net11.0-ios/ios-arm64/publish/`).

## Mac Catalyst (Mac App Store)

```bash
dotnet publish -f net11.0-maccatalyst -c Release \
  -p:CodesignKey="Apple Distribution: <Team Name> (<TEAMID>)" \
  -p:CodesignProvision="<Mac profile name>" \
  -p:CodesignEntitlements="Platforms/MacCatalyst/Entitlements.plist" \
  -p:EnablePackageSigning=true \
  -p:PackageSigningKey="3rd Party Mac Developer Installer: <Team Name> (<TEAMID>)"
```

Desktop publishing creates a `.pkg` by default (`CreatePackage=true`), and the
build log prints its path ("Created the package: ..."). It sits in the publish
directory (under the runtime identifier folder when one is set).

Checklist. Each item has broken real store builds:

- **Use a provisioning profile created for the *Mac* platform, not *Mac
  Catalyst*.** In the developer portal, an App Store profile for a Catalyst app
  can be created for either platform. The App Store Connect API calls them
  `MAC_APP_STORE` and `MAC_CATALYST_APP_STORE`. With the Mac Catalyst type,
  .NET 11 builds have been seen to pass the build, the upload and App Store
  processing, and then quit before `main` when installed from TestFlight, with:
  `Library not loaded: @executable_path/../../Contents/MonoBundle/libSystem.Globalization.Native.dylib ... (security policy does not allow @ path expansion)`.
  The default CoreCLR runtime ships as dylibs that the executable loads through
  `@executable_path`. When you see this exact error, check the profile type
  first; recreating the profile for the Mac platform (`MAC_APP_STORE`) and
  re-signing fixed it (dotnet/macios#14686).
- **Sign the `.pkg` with the installer certificate.** The app is signed with
  `CodesignKey`; the package needs `EnablePackageSigning=true` and a
  "Mac Installer Distribution" / "3rd Party Mac Developer Installer"
  `PackageSigningKey`.
- **Entitlements.** Mac App Store apps must enable the App Sandbox
  (`com.apple.security.app-sandbox`). Add only what the app uses, for example
  `com.apple.security.network.client` for outgoing network calls. Apps that
  use `SecureStorage` need a keychain access group. Keep the Debug-only
  DevFlow `network.server` entitlement out of the store entitlements.
- **Bundle name.** Since .NET 10, desktop apps name the `.app` folder after
  `ApplicationTitle`. App Store Connect rejects folder names that start with a
  dot (ITMS-90331), for example ".NET Something.app", and the build doesn't
  warn. There is no public property for the folder name; set the internal one
  for Mac Catalyst only:

  ```xml
  <PropertyGroup Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'maccatalyst'">
    <_AppBundleName>My App</_AppBundleName>
  </PropertyGroup>
  ```

- **`ITSAppUsesNonExemptEncryption`** and **`LSApplicationCategoryType`** in
  `Platforms/MacCatalyst/Info.plist` (the template has them commented out).

## Uploading to App Store Connect

Create an App Store Connect API key (Users and Access → Integrations) and keep
the `.p8` file in the CI secret store. Then upload both the `.ipa` and the
`.pkg` with `altool`:

```bash
mkdir -p ~/.appstoreconnect/private_keys
cp "$ASC_KEY_PATH" ~/.appstoreconnect/private_keys/AuthKey_$ASC_KEY_ID.p8

xcrun altool --upload-package path/to/App.ipa --api-key "$ASC_KEY_ID" --api-issuer "$ASC_ISSUER_ID"
xcrun altool --upload-package path/to/App.pkg --api-key "$ASC_KEY_ID" --api-issuer "$ASC_ISSUER_ID"
```

`altool` looks for `AuthKey_<key id>.p8` in `~/.appstoreconnect/private_keys`
(and a few other folders; see `xcrun altool --help`). Option names have changed
between Xcode versions (older releases use `--apiKey` / `--apiIssuer` and need
`--type`), so check `xcrun altool --help` on the build machine.

In CI, import the certificates into a temporary keychain and install the
provisioning profiles before `dotnet publish`. The App Store Connect API can
also list and create provisioning profiles, which helps when a profile has to
be replaced (for example a Mac Catalyst-type profile).

## Android (Google Play)

```bash
dotnet publish -f net11.0-android -c Release \
  -p:AndroidPackageFormat=aab \
  -p:AndroidKeyStore=true \
  -p:AndroidSigningKeyStore=upload.keystore \
  -p:AndroidSigningKeyAlias=upload \
  -p:AndroidSigningKeyPass=env:ANDROID_KEY_PASS \
  -p:AndroidSigningStorePass=env:ANDROID_STORE_PASS
```

Use the `env:` or `file:` prefix so passwords aren't on the command line.
A binary log can still capture environment variables, so prefer `file:` with
CI-managed secret files when you collect binlogs, and treat signing binlogs as
sensitive. Upload the `.aab` from the publish directory. Google Play re-signs
the app with the app signing key; keep the upload key safe because it's
needed for every update.

## Windows (Microsoft Store)

The MAUI template sets `WindowsPackageType` to `None` (unpackaged). For the
Store, publish an MSIX:

```bash
dotnet publish -f net11.0-windows10.0.19041.0 -c Release -p:EnableMsixTooling=true -p:WindowsPackageType=MSIX
```

Associate the app with its Partner Center identity so the `Package.appxmanifest`
publisher matches the Store. Packaged and unpackaged apps can behave
differently (file locations, app data paths), so test the MSIX, not only the
unpackaged build.

## Validation Checklist

- Every signing secret lives outside the repository.
- `ApplicationVersion` increased for this upload.
- The store build was installed from the store channel (TestFlight, Play
  internal testing, MSIX) and launched on each platform.
- Mac Catalyst: the profile was created for the Mac platform, the `.pkg` is
  signed with the installer certificate, the sandbox entitlement is present,
  and the `.app` name doesn't start with a dot.
