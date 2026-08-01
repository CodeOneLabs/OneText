# Roadmap

Where the project stands and what comes next, with the measurements behind
each decision. Milestones M0–M5 are done; the numbered sections below are the
plan from here.

## Where we are (2026-08-01)

Done: package scaffolding (M0), HarfBuzz shaping (M1), Burst SDF atlas (M2),
the Unicode algorithms (M3 — UAX #9/#14/#29, all validated against the full
UCD conformance suites), layout (M4 — wrapping, alignment, fallback, variable
fonts), and the uGUI components (M5 — label, input field, links, inspectors).

Measured on an M-series Mac, 50 labels, Noto Sans 24px:

| | HappyText | TextMeshPro |
|---|---|---|
| rebuild, same text | 51 µs/label | 62 µs/label |
| rebuild, changed text, tiles cached | 56 µs/label | — |
| rebuild, changed text, new tiles | 116 µs/label | 68 µs/label |
| atlas upload | 521 µs/frame, only when something baked | pre-baked |
| atlas memory | 4 MB shared by every font | per font asset |

Layout runs at ~1500 chars/ms, shaping at ~13.5k (Latin) and ~11.6k (Arabic)
chars/ms. We are ahead everywhere except the first appearance of a glyph,
where TMP pays the cost offline and we pay it live.

Known gaps: single-channel SDF rounds sharp junction corners (MSDF is the
cure), the atlas evicts whole layers at a time, natives ship for macOS only,
and there is no rich text.

## M6 — Atlas at scale

The dynamic atlas is the right architecture (no pre-baking, no missing
glyphs, fallback that actually works, fixed memory), but its bookkeeping is
crude, and that is what decides whether CJK is usable.

At 48px a CJK tile is roughly 56×56 px: about 330 per layer, ~1300 across the
four layers. A Korean or Chinese screen at more than one size overflows that,
and today overflow means **evicting an entire layer**, which re-rasterizes
everything that layer held. That is the failure mode to remove.

1. **Adaptive tile sizing.** Tiles are currently padded uniformly; simple
   glyphs do not need the same footprint as complex ones.
2. **Defragmentation and per-tile eviction.** Replace whole-layer recycling
   with per-tile reclamation plus compaction, so pressure degrades smoothly
   instead of cliff-edging.
3. **Configurable budget.** Atlas size and layer count are constants today
   (1024², 4 layers). A CJK project must be able to spend 16 MB.
4. **Prewarm.** Rasterize a charset ahead of time so first appearance does not
   hitch. How the charset is defined matters more than the API:
   - **record while playing** (the default): log every (font, glyph, ppem)
     actually rasterized during a play session and write it out as a charset
     asset. The game reports its own usage — localization, UGC and generated
     strings included — instead of the developer guessing.
   - **project scan**: labels in scenes/prefabs plus localization tables.
     Catches static UI, misses runtime strings.
   - **explicit ranges** (ASCII, Latin-1, KS X 1001 Hangul, common Han) for
     user-generated content that cannot be known in advance.
   - **frequency lists** for CJK, where full coverage is not an option.
   Prewarm must stop at the atlas budget and report what did not fit; silently
   overflowing is the thrash it was meant to prevent.
5. **Partial upload.** `Texture2DArray.Apply` costs 521 µs because it uploads
   all 4 MB. `Graphics.CopyTexture` from a staging texture would upload only
   the tile, guarded by `SystemInfo.copyTextureSupport` for WebGL.

## M7 — Rich text, sprites, emoji

Markup (`<b> <i> <color> <size> <font> <align> <mark> <nobr>`) rides on the
run splitting the layout engine already does: a style range becomes another
reason to start a new run. `<b>` maps to a variable font's `wght` axis when
there is one, and to the fallback stack's bold face otherwise.

Inline sprites and color emoji get a **second RGBA `Texture2DArray` sampled by
the same shader and material**, not a submesh. A `Texture2DArray` has one
format for all slices, so color cannot live in the R8 SDF array, and the SDF
coverage math (smoothstep around the 0.5 isoline) would binarize a color
image. The path flag fits in the unused `w` of the existing `vmax` vertex
channel, so no new vertex data and no extra draw call. A submesh becomes
necessary only if sprites ever need a different blend or stencil state, which
is per-material and cannot be switched per fragment.

## M8 — Platforms

Prebuilt HarfBuzz natives for Windows, Linux, Android and iOS (the P/Invoke
layer already branches for `__Internal` on iOS). WebGL is the real work:
HarfBuzz compiled to wasm with Emscripten, matched to the editor's toolchain,
trimmed with the tiny-build options since we only use hb-shape and hb-draw.

## M9 — MSDF

Multi-channel distance fields preserve sharp corners, which is the one place
our rendering is honestly behind. It changes the atlas format (RGB instead of
R8) and the shader's coverage math, so it lands after the atlas work above.

## Benchmarking

`Tests/Editor/PerformanceTests.cs` holds the budgets; every test logs its real
number as a `[perf]` line, and CI runs them on 2021.3 and Unity 6.

The head-to-head against TextMeshPro lives in the dev project, not in the
package, so shipping never depends on TMP. UniText 1.0 is open source and
takes the same dynamic-atlas approach (runtime Burst rasterization, one global
`Texture2DArray`, LRU eviction, adaptive tile sizes, defragmentation), and
publishes a "3–21× faster than TextMeshPro" claim without stated methodology.
Reproducing that comparison under our own conditions is worth doing —
**by measuring the built package, not by reading its source**, which
`CONTRIBUTING.md` rules out.
