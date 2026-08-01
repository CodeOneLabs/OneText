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
| atlas upload | 175 µs for 10 new tiles (637 µs if the whole array goes up) | pre-baked |
| atlas memory | 4 MB shared by every font, configurable | per font asset |

Layout runs at ~1500 chars/ms, shaping at ~13.5k (Latin) and ~11.6k (Arabic)
chars/ms. We are ahead everywhere except the first appearance of a glyph,
where TMP pays the cost offline and we pay it live.

Known gaps: single-channel SDF rounds sharp junction corners (MSDF is the
cure), natives ship for macOS only, and there is no rich text.

## M6 — Atlas at scale — done

The dynamic atlas is the right architecture (no pre-baking, no missing glyphs,
fallback that actually works, fixed memory), but its bookkeeping decided
whether CJK was usable, and it was crude: when a tile did not fit, the atlas
recycled **an entire layer**, re-rasterizing everything that layer held.

What replaced it, and what each part measures:

1. **Per-tile eviction.** The least recently used *tile* is freed, its span
   returns to its shelf and merges with neighbouring free spans. Eviction picks
   its target by shape, not only by age: a freed 40px tile does nothing for a
   90px one, so the atlas prefers the oldest tile on a shelf of the right
   height, and otherwise works through the coldest shelf until it empties and
   can re-type itself. Tiles touched since the last upload are spared, so a
   label's rebuild cannot evict the tiles it just placed. Overflowing a single
   512² layer with Latin at 96ppem now ends at 46 tiles and 72% occupancy after
   6 evictions; layer recycling would have left it empty.

2. **Defragmentation.** When the space exists but is too scattered to fit a
   tile, the atlas repacks every live tile, tallest first. Same workload, same
   sequence, defrag off vs on: **106 tiles at 14.9% occupancy vs 193 tiles at
   35.2%**, and **9 further tiles before the next eviction vs 78**. Repacking
   moves tiles, so `GlyphAtlas.Version` changes and meshes rebuild — text
   rendered after 2051 evictions and 6 compactions is **pixel-identical** to
   text rendered before them (0 of 480,000 pixels differ).

3. **Shelf heights on a ladder.** A shelf's height used to be set by whatever
   landed on it first, which both wasted the difference on every later tile and
   left shelves nothing else could reuse. Heights now snap to a ~25% ladder, and
   an emptied shelf re-types itself to whatever needs it next.

4. **Configurable budget.** `Project Settings > HappyText` sets atlas size and
   layer count (256²–4096², 1–16 layers) and shows what the budget buys and
   what the live atlas is doing with it. The number that motivated the
   milestone, measured with a system Korean font at 48px: **4 MB holds 1583 of
   the 2350 KS X 1001 Hangul syllables; 16 MB holds all 2350 at 31%
   occupancy.**

5. **Prewarm.** `HappyTextCharset` lists characters, ranges and sizes;
   `AtlasPrewarm` shapes each character the way a label does — same clustering,
   same cache key — so prewarmed tiles are the ones labels look up. It stops
   when the atlas reaches its fill limit *or* starts evicting (which means the
   pass has begun overwriting its own work) and reports what did not fit.
   Charsets are filled by recording a play session (the game reports its own
   usage, localization and UGC included), scanning the project's labels, adding
   Unicode ranges, or pasting a frequency list. Cursive scripts whose tiles
   depend on neighbouring glyphs are left to the live path; isolated glyphs —
   Latin, CJK, Hangul, Kana, where the pressure is — all warm correctly.

6. **Partial upload.** `Texture2DArray.Apply` uploads all 4 MB whatever changed.
   Dirty tiles are now packed into one staging texture, uploaded once, and
   blitted into the array with `Graphics.CopyTexture`, guarded by
   `SystemInfo.copyTextureSupport` (WebGL 1 falls back to the full `Apply`).
   **10 new tiles: 175 µs, against 637 µs for the full upload.** Two findings
   worth keeping: one `Apply` per tile is *slower* than uploading the whole
   array, because an `Apply` costs mostly fixed overhead rather than bytes; and
   the per-byte copy loops that fed it cost more than the upload itself, so
   every tile copy is a row-wise `NativeArray.Copy`.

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
