# Native binaries

HappyText links one native library, HarfBuzz, and ships a prebuilt copy for
every platform it supports. This file records where those copies come from,
what was checked before they were committed, and how to replace them.

## Where they come from

All of them are from the `HarfBuzzSharp.NativeAssets.*` NuGet packages —
Microsoft's builds for SkiaSharp, MIT licensed, one build tree, one HarfBuzz
version across every platform. Building HarfBuzz five ways ourselves would be
five toolchains to keep working and five chances for the platforms to drift
apart in ways nobody notices until a script stops joining on one of them.

Current version: **14.2.1.1** (HarfBuzz **14.2.1**).

| Platform | Package | Source path in the package |
|---|---|---|
| macOS | `HarfBuzzSharp.NativeAssets.macOS` | `runtimes/osx/native/libHarfBuzzSharp.dylib` |
| Windows x64 | `HarfBuzzSharp.NativeAssets.Win32` | `runtimes/win-x64/native/libHarfBuzzSharp.dll` |
| Windows x86 | `HarfBuzzSharp.NativeAssets.Win32` | `runtimes/win-x86/native/libHarfBuzzSharp.dll` |
| Windows ARM64 | `HarfBuzzSharp.NativeAssets.Win32` | `runtimes/win-arm64/native/libHarfBuzzSharp.dll` |
| Linux x64 | `HarfBuzzSharp.NativeAssets.Linux` | `runtimes/linux-x64/native/libHarfBuzzSharp.so` |
| Android arm64-v8a | `HarfBuzzSharp.NativeAssets.Android` | `runtimes/android-arm64/native/libHarfBuzzSharp.so` |
| Android armeabi-v7a | `HarfBuzzSharp.NativeAssets.Android` | `runtimes/android-arm/native/libHarfBuzzSharp.so` |
| Android x86_64 | `HarfBuzzSharp.NativeAssets.Android` | `runtimes/android-x64/native/libHarfBuzzSharp.so` |
| iOS device | `HarfBuzzSharp.NativeAssets.iOS` | `runtimes/ios/native/libHarfBuzzSharp.framework` |
| iOS simulator | `HarfBuzzSharp.NativeAssets.iOS` | `runtimes/iossimulator/native/libHarfBuzzSharp.framework` |

Linux ships x64 only, because that is the only Linux target Unity's standalone
player builds for. WebGL is absent on purpose: it is the one platform that
needs a real toolchain (Emscripten, matched to the editor's version) and it
gets its own milestone.

## What was checked before committing

Every binary, at vendor time:

- **`hb_shape` and `hb_font_draw_glyph` are exported.** Shaping and outlines
  are the two things the engine cannot do without.
- **31 `hb_subset_*` symbols are exported.** `harfbuzz-subset` is a separate
  library in HarfBuzz's build, so a binary can be a perfectly good shaper and
  still have no subsetting. If one platform dropped it, subsetting would become
  a feature that exists or not depending on which platform loaded — worse than
  not having the feature. `HarfBuzzSubset.IsAvailable` asks the same question at
  runtime, and `NativesTests` asserts it for the host.
- **Android 64-bit libraries are 16 KB page aligned** (`PT_LOAD` alignment
  `0x4000`). Google Play requires this of 64-bit libraries, and the rejection
  arrives at submission rather than at build. Unity records what it found as
  `Is16KbAligned` in the plugin's `.meta`, and `NativesTests` asserts it.

## Two modifications, and why

The iOS device framework is not committed byte-for-byte:

1. **Thinned to arm64.** The package's device framework is a fat binary of
   arm64 plus a legacy `x86_64` slice built against the device SDK. The modern
   simulator framework sits beside it and is what simulator builds should use,
   so the extra slice is 2.8 MB of nothing.
2. **`Info.plist` corrected.** Microsoft's device framework ships a *simulator*
   `Info.plist` — `CFBundleSupportedPlatforms: [iPhoneSimulator]`,
   `DTPlatformName: iphonesimulator`. Left alone, that framework fails device
   install and App Store validation. The keys are set to `iPhoneOS` /
   `iphoneos`.

The `_CodeSignature` directories are removed from both frameworks: thinning
invalidates the signature, and Xcode re-signs embedded frameworks at build time
regardless.

iOS is also the reason `HarfBuzzApi.Lib` is conditional. The vendored iOS
binary is a **dynamic framework**, not a static library, so `__Internal` — the
name for something linked into the executable — is wrong there; the framework
is resolved by name, `libHarfBuzzSharp`. Getting that backwards still compiles,
and fails at the first shaping call, on device only.

## Re-vendoring

```bash
V=14.2.1.1
for p in win32 linux android ios macos; do
  curl -sLO "https://api.nuget.org/v3-flatcontainer/harfbuzzsharp.nativeassets.$p/$V/harfbuzzsharp.nativeassets.$p.$V.nupkg"
  unzip -qo "harfbuzzsharp.nativeassets.$p.$V.nupkg" -d "$p"
done
```

Copy the files to the paths in `Runtime/Plugins/` above, redo the two iOS
modifications, then let Unity write the import settings rather than editing
`.meta` YAML by hand:

```
Unity -batchmode -nographics -quit -projectPath <dev-project> \
      -executeMethod HappyText.Editor.NativePluginSettings.ApplyBatch
```

Every one of these files is called `libHarfBuzzSharp`, and Unity refuses a
build when two plugins of the same name are enabled for one platform — which is
exactly what a hand-written platform mask gets wrong. `NativesTests` fails if a
binary is missing, marked Any Platform, tagged for the wrong CPU, not 16 KB
aligned, or (on iOS) not embedded.

## Licence

MIT, both HarfBuzz and the HarfBuzzSharp packaging. The licence text is
vendored at `Runtime/Plugins/macOS/HarfBuzzSharp-LICENSE.txt` and applies to
every binary here — they are one build tree.
