# Third-party notices

HappyText will ship with the following native libraries. Notices below are
placeholders until the binaries land (M1); the exact license texts will be
vendored alongside the binaries.

## HarfBuzz

OpenType text shaping engine. Licensed under the "Old MIT" license.
https://github.com/harfbuzz/harfbuzz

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
