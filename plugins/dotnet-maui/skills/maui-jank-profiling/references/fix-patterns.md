# Fix patterns for MAUI UI jank (outside list recycling)

## Peer churn

**Symptom:** many `Explicit ... GC` lines per interaction on Android, and long
frames that overlap them with the main thread sleeping.

Common culprits:

- Assigning a new brush or color every animation tick:

  ```csharp
  // Each tick creates a new native Drawable (a Java peer)
  page.Animate("dim", v => page.Background = new SolidColorBrush(Colors.Black.WithAlpha((float)v)), 0, 0.45, 16, 220);
  ```

  Use a dedicated full-bleed layer with a fixed color and animate its
  `Opacity` instead, which maps to `View.setAlpha` and allocates nothing:

  ```xml
  <Grid SafeAreaEdges="None">
    <Grid x:Name="Dim" SafeAreaEdges="None" InputTransparent="True" Opacity="0" BackgroundColor="#73000000" />
    <Grid><!-- content keeps the default (Container) safe area --></Grid>
  </Grid>
  ```

  `Layout` defaults to `SafeAreaEdges=Container`, so a dim layer inside a
  Container-inset root can't reach the status bar. Make the root `None` and
  wrap the existing content in a default Grid, so the content's layout doesn't
  change.
- Creating drawables, paints or Java listener objects inside `SizeChanged`,
  converters, bindings or `PropertyChanged` handlers that fire during scrolls or
  animations.
- Re-applying resources or styles in handlers that fire often (window insets,
  size changes, theme notifications).

## Open and close cost

**Symptom:** long `dispatchInputEvent MotionEvent UP` slices (20–130 ms), a
popup appears late, or closing it hitches.

- Don't construct a page per tap (`new MyPopup()` + `PushModalAsync`). Keep a
  long-lived instance and prewarm it after the host page appears, never in the
  startup path. Set `HandlerProperties.DisconnectPolicy="Manual"` so its native
  views survive between pushes.
- With a reused page:
  - re-run its entrance animation from `OnAppearing` (one-time `Loaded`
    handlers won't fire again);
  - reset it in `OnDisappearing`, because Back can skip your close animation;
  - guard against pushing an instance that's still shown.
- Behaviors that apply native state once in `Loaded` (rounded backgrounds, for
  example) must re-apply it on every `Loaded`. MAUI re-maps platform properties
  when a reused page is shown again.
- MAUI Android modal pages get a new Dialog window per push. That's about
  30–40 ms of framework cost on any runtime. Use an in-page overlay if that
  matters.
- Measure the dismissal users actually use. Back and a backdrop tap often run
  different code.

## JIT

CoreCLR Android Release uses partial ReadyToRun by default: only methods in
the MAUI profiles plus the app's profile are precompiled, and the rest starts in
tier-0 JIT.

- Rule out a disabled ReadyToRun first (`check_env.sh`).
- Test with `-p:MauiEnableFullReadyToRun=true`: a much larger APK, but if frame
  times barely move, JIT isn't the problem.
- If it is the problem, capture a MIBC profile that covers the interaction
  (`maui profile startup --format mibc` or `maui profile manual --format mibc`),
  or use NativeAOT if the app supports it.

## Layout

- Long `measure`/`layout` with the main thread running usually means deep
  nesting, `Auto` sizing chains inside row templates, or properties that change
  layout being set during a scroll or animation.
- Animate `TranslationX/Y`, `Scale` and `Opacity`, which don't re-lay out.
  Don't animate `Margin`, `Padding` or `HeightRequest`.
- Watch for re-measure storms: one property change invalidating a whole page
  or list. Count `MeasureOverride` calls to confirm.

## GC tuning (last resort)

`DOTNET_GCgen0size` in an `AndroidEnvironment` file reduces how often GCs (and
GC-bridge passes) happen, but each remaining pause gets longer as more dead
peers pile up. One measurement: 5 → 0 bridge GCs in a short popup workload, but
~230 ms stalls in a longer session. Ship it only with measured pause lengths,
and prefer fixing the churn.

```xml
<ItemGroup Condition="$(TargetFramework.Contains('-android'))">
  <AndroidEnvironment Include="Platforms/Android/gc.env" />
</ItemGroup>
```
