# Benchmarks

Everything here is produced by the harness in `Editor/Benchmarks`, on this
machine, from a seeded corpus. To reproduce:

```
Unity -batchmode -quit -nographics -projectPath <dev project> \
      -executeMethod CompoundBench.RunAll -happyOut <dir>
```

`CompoundBench` lives in the dev project because it references TextMeshPro;
the scenarios themselves are in the package, so both systems run the identical
scene, strings and frame loop.

## What is measured

The window covers a text change plus `Canvas.ForceUpdateCanvases()` — layout,
shaping, glyph baking, atlas upload and mesh building. The median is the steady
state; **p99 and max are the numbers a player feels**, and they are where these
two systems differ most.

Both systems rasterize at the same density: HappyText's largest bucket in these
scenarios is 32 px/em with 4 px of spread, and the TMP font assets are created
at 32 pt sampling with 4 px padding rather than TMP's default of 90/9. At 90 pt
TMP does several times the rasterization work per glyph and holds several times
the atlas, which would flatter these numbers rather than explain them.

Draw groups are distinct material+texture pairs — what decides whether uGUI can
batch — counted structurally, because a hand-driven render does not tick the
engine's own batch statistics. Allocation is a managed heap delta, so it is a
floor. The editor's null graphics device means absolute microseconds are not a
device measurement; the ratios are symmetric across systems.

## Scenarios

- **C1 global UI** — a live-service HUD: 40 static and 20 changing labels,
  three faces, three sizes, and a language switch a third of the way in.
- **C2 chat stream** — 30 lines of mixed Korean/Japanese/English, one replaced
  every frame for 2000 frames. Glyph churn that no realistic charset covers.
- **C3 world-space labels** — 200 nameplates and damage numbers on a moving
  camera.

## Results

Unity 6000.0.77f1, Apple M4 Pro, null graphics device. Median of 3 repetitions
per cell, chosen by p99.

| Scenario | System | Median ms | p99 ms | Max ms | Draw groups | Texture | Coverage |
|---|---|---|---|---|---|---|---|
| C2 | HappyText 4 MB | **0.220** | **0.496** | 1.23 | **1** | 4 MB | full |
| C2 | HappyText 16 MB | 0.208 | 0.473 | 0.61 | 1 | 16 MB | full |
| C2 | TMP dynamic 1024² | 0.648 | 10.369 | 12.75 | 6 | 9 MB → grows | full |
| C2 | TMP dynamic 2048² +prewarm | 3.714 | 16.021 | 24.53 | 2 | 20 MB → grows | full |
| C2 | TMP static 1024² | 0.096 | 0.176 | 0.28 | 2 | 3 MB | **60 %** |
| C1 | HappyText 4 MB | 0.436 | 1.502 | 6.84 | **1** | 4 MB | full |
| C1 | TMP dynamic 1024² | 0.466 | 14.905 | **352.5** | 5 | 4 MB → grows | full |
| C1 | TMP static 1024² | 0.526 | 0.920 | 2.49 | 8 | 3 MB | full |
| C3 | HappyText 4 MB | 0.689 | 0.802 | 0.85 | **1** | 4 MB | full |
| C3 | TMP dynamic 1024² | 0.635 | 0.812 | 3.89 | 3 | 2 MB → grows | full |
| C3 | TMP static 1024² | 0.629 | 0.757 | 0.81 | 5 | 3 MB | full |

Coverage is the share of the last frame's characters the font asset can
actually draw, asked of the asset directly — TMP substitutes a replacement for
a character it cannot find, so a generated mesh looks complete either way. The
78 % ceiling the dynamic runs hit in C2 is the system CJK font's own coverage
of the mixed corpus and applies to both systems equally; the static column is
scaled against that same ceiling.

## UniText

[UniText](https://github.com/LightSideKittens/UniText) 1.0 (MIT) is the other
HarfBuzz-based text engine for Unity, and the one whose performance claims
prompted this harness. It was measured the same way, through the same
`ITextSubject` interface, at the same 32 pt sampling and 4 px spread. The
adapter is kept at `Docs/benchmarks/UniTextSubject.cs.txt`; the full three-way
report is `Docs/benchmarks/three-way-report.md`.

Its implementation was deliberately not read — only the package's public
signatures and its Getting Started guide. Two things a black-box adapter has to
know: a font asset created through `CreateFontAsset` needs `LoadFontFace` and a
first glyph before it has an atlas, and the first assignment to `Appearance` on
a component built entirely from script throws (the second one takes; the guide
notes that Project Settings defaults apply only when the component is added
through the Inspector).

| Scenario | System | Median ms | p99 ms | Max ms | Draw groups | Alloc/frame | Texture |
|---|---|---|---|---|---|---|---|
| C2 | HappyText 4 MB | **0.224** | **0.500** | 3.04 | 1 | 10.6 KB | 4 MB fixed |
| C2 | UniText 1024² | 0.256 | 0.684 | 1.15 | 1 | **1.3 KB** | 9 MB → grows |
| C2 | TMP dynamic 1024² | 0.587 | 10.101 | 11.09 | 6 | 40.0 KB | 11 MB → grows |
| C1 | HappyText 4 MB | **0.435** | 1.432 | 6.71 | 1 | 20.2 KB | 4 MB fixed |
| C1 | UniText 1024² | 0.506 | **1.237** | **3.05** | 1 | **1.7 KB** | 4 MB → grows |
| C1 | TMP dynamic 1024² | 0.455 | 14.892 | 347.31 | 5 | 18.0 KB | 4 MB → grows |
| C3 | HappyText 4 MB | **0.712** | **0.964** | 3.90 | 1 | 38.1 KB | 4 MB fixed |
| C3 | UniText 1024² | 0.997 | 1.080 | **1.11** | 1 | **1.6 KB** | 2 MB → grows |
| C3 | TMP dynamic 1024² | 0.627 | 0.729 | 0.79 | 3 | 1.6 KB | 3 MB → grows |

All three draw the same characters — 78 % in C2 is the system CJK font's own
coverage of the mixed corpus, identical for every system.

This is a close race, and the "3–21×" figure is not mysterious once the
comparison is stated: **we reproduce that whole range ourselves against TMP
dynamic**, from 2.6× at the C2 median to 21× at C2 p99, purely by choosing
which TMP configuration to stand next to. It is a fact about TMP's dynamic
atlas, not a fact about any particular engine.

Against UniText specifically: HappyText is ahead at the median in all three
scenarios (1.1×, 1.2×, 1.4×) and at p99 in two of three; UniText is ahead on
worst-frame in all three, and decisively ahead on allocation — 1–2 KB a frame
against our 10–38 KB, which is our clearest loss in this table and the next
thing worth fixing. Both hold one material+texture pair. UniText's atlas grows
with the charset (9 MB in C2 and climbing); HappyText's stays at the budget it
was given.

## What the numbers say

**Where HappyText wins.** A charset nobody can enumerate ahead of time. In C2,
TMP's dynamic atlas costs a 10–16 ms hitch at p99 against 0.5 ms, and its
texture memory grows to 9–20 MB and keeps going, while HappyText holds the
budget it was configured with — 4 MB, 88 % full, 1,752 evictions, and no
degradation over 2000 frames. In C1 the language switch produces a 350 ms
frame in TMP and a 6.8 ms one here. Everything draws in one material+texture
pair regardless of how many faces and sizes are on screen.

**Where TMP wins.** A charset that is known ahead of time and fully baked. TMP
static is 2× faster than HappyText at the median in C2 — when it draws only
60 % of the text. With full coverage (C1, C3) it is close to level: slightly
behind at the median, ahead at p99 in C1, at the cost of 5–8 draw groups
against 1. If a project's text is a fixed Latin charset known at build time,
prebaked TMP is a good answer and this table says so.

The claim is therefore not "faster than TMP". It is: **at the same
rasterization density and with the same text drawn, HappyText's worst frames
are 3–20× cheaper in dynamic-charset workloads, in a fixed memory budget that
does not grow.**
