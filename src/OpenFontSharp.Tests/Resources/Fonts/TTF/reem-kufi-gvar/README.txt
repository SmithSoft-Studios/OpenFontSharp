This renamed, reduced test font is derived from Reem Kufi Fun by the Reem Kufi
Project Authors, available from Google Fonts at revision
9161d803c3b2bef1eb8c711af204f27449dca71. The source font is licensed under the
SIL Open Font License 1.1; see OFL.txt.

The fixture retains glyphs for U+0069, U+064B and U+0653 and the required
composite components, removes layout tables, and uses the OpenFontSharp Gvar
Test family name. It preserves the variable wght axis and contains adjacent
equal gvar offsets for the first, middle and last glyphs without variation
data.

The compact .fonttools.gz reference was generated with fontTools 4.60.2 by
instantiating the fixture at wght=400 and recording every glyph's expanded
outline points, on-curve flags, contour endpoints, advance and bearing.

To regenerate, provide the upstream variable font as the first argument:

python generate.py ReemKufiFun.ttf OpenFontSharp-Gvar-Test.ttf OpenFontSharp-Gvar-Test.fonttools.gz
