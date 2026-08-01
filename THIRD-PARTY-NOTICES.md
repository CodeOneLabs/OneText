# Third-party notices

## HarfBuzz

OpenType text shaping engine, including `harfbuzz-subset`. Licensed under the
"Old MIT" license. https://github.com/harfbuzz/harfbuzz

The binaries in `Runtime/Plugins/` are HarfBuzz 14.2.1 as built and packaged by
the `HarfBuzzSharp.NativeAssets.*` NuGet packages (14.2.1.1), which are MIT
licensed. The licence text is vendored at
`Runtime/Plugins/macOS/HarfBuzzSharp-LICENSE.txt` and covers every platform's
binary — they come from one build tree. `Docs/NATIVES.md` records the exact
package and path each file came from, what was verified before committing it,
and the two modifications made to the iOS device framework (thinned to arm64,
and its `Info.plist` corrected from a simulator one).

## FreeType

Font parsing and outline extraction. Used under the FreeType License (FTL),
which requires this attribution:

> Portions of this software are copyright © The FreeType Project
> (www.freetype.org). All rights reserved.

https://freetype.org

## Unicode Character Database

Break property tables in `Runtime/Core/Unicode/*.g.cs` are generated from the
UCD (version 17.0.0) by the scripts in `Tools/`, and the conformance test files
in `Tests/UnicodeData/` are shipped verbatim. Both are © Unicode, Inc., under
the Unicode License v3. https://www.unicode.org/license.txt

## Noto fonts (test data)

`Tests/Fonts/` contains Noto Sans, Noto Sans Arabic and the Noto Sans variable
font, used only by the test suite. They are licensed under the SIL Open Font
License 1.1; the license text is in `Tests/Fonts/OFL.txt`.
https://github.com/notofonts
