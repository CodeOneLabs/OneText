# Contributing to HappyText

Thanks for your interest! A few ground rules keep this project healthy.

## Clean-room policy

HappyText is developed **from public specifications and permissively-licensed
open-source references only**:

- Unicode Standard Annexes (UAX #9, #14, #29) and the Unicode Character Database
- OpenType / TrueType specifications
- HarfBuzz documentation, API, and test suite
- FreeType documentation and API
- Open-source engines with compatible licenses (e.g. Chromium's text stack,
  msdfgen) — for study, with attribution when code is derived

**Do not** reference the source code of proprietary or commercial text
solutions for Unity (including decompiled output, or their public repositories)
when contributing. If you have studied such code in depth, please say so in
your PR so we can review accordingly. Feature-level inspiration ("X can do
this, we should too") is fine; implementation-level reference is not.

## Testing

Unicode algorithm implementations must pass the official Unicode test files
(`BidiTest.txt`, `LineBreakTest.txt`, `GraphemeBreakTest.txt`, etc.).
Shaping-path changes should be validated against HarfBuzz's expected outputs.

## Code style

- C# with Unity conventions; `HappyText` root namespace.
- Core (`Runtime/Core`) must not reference uGUI or any UI framework.
- No per-frame allocations in the text pipeline; pool everything.
