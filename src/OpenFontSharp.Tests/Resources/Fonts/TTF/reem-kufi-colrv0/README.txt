OpenFontSharp-COLRv0-Test.ttf is a modified default-instance subset of
Reem Kufi Fun, licensed under SIL OFL 1.1; see OFL.txt. It is a test
font, not the original release or a production font.

Source:
https://github.com/google/fonts/blob/9161d803c3b2bef1eb8c711af204f27449dca71d/ofl/reemkufifun/ReemKufiFun%5Bwght%5D.ttf
Source SHA-256: d1342cebd08afc04a51bf9a28e5ac6a8299c5716c47df9b7ea27f94653aaa40f
Fixture SHA-256: 3a3413f1b3d48eda4afb44b0420af8318fb7dede34bea910e6fd4ccadcfe0067

The source license reserves the font name "Josefin Sans". Primary family and
PostScript names in the derivative are replaced with OpenFontSharp test names;
copyright and trademark records and the full license notice are retained.
Generated using fontTools 4.60.2:
  python generate.py ReemKufiFun.ttf OpenFontSharp-COLRv0-Test.ttf

The generator instances wght=400, retains U+0069, U+064B and U+0653 and
their glyph dependencies, and drops GSUB, GPOS and GDEF. The 11-glyph fixture
has COLR version 0, three base glyphs and four layers, and one CPAL palette
with three colors. fontTools comparisons against the original variable font's
default instance matched the selected layers' decomposed outlines, horizontal
metrics, palette indices and resolved colors; base horizontal metrics matched.

OpenFontSharp's reduced subset retaining source glyphs 1 and 8 (plus
dependencies) was separately loaded with fontTools 4.60.2: all six glyphs'
decomposed outlines, advances and bearings matched, the cmap was checked, every
table checksum and the whole-font checksum validated, and COLR/CPAL were absent.
The tests cover reading, trim/restore, subsetting and malformed layer counts.
They do not render color glyphs, verify Arabic shaping or non-default variations,
or demonstrate color-preserving reduced subsetting.
