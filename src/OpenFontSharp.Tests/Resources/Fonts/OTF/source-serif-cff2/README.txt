OpenFontSharp-Test-CFF2.otf is a modified subset of Adobe Source Serif 4
Variable Roman, licensed under SIL OFL 1.1; see OFL.txt. Its source is:
https://github.com/adobe-fonts/source-serif/blob/80d3f8894c09c937bebfa9011247d2e1c79fd6f4/VAR/SourceSerif4Variable-Roman.otf
Source SHA-256: 867b73c6a954a4a64616906d179f94572a748790a1d022ebeeff07f56ea0221a
Fixture SHA-256: 6020ee6518748132648e46d93594aabbec4f0f889c7772c872bcf916980cbb72

The Source reserved font name was removed from derivative naming records,
while copyright and trademark notices were retained. This is a test font,
not the original release or a production font.

Generated with fontTools 4.60.2:
python -m fontTools.subset SourceSerif4Variable-Roman.otf --unicodes=U+0041,U+00E9 --notdef-glyph --notdef-outline --name-IDs='*' --output-file=intermediate.otf
Then load intermediate.otf with fontTools.ttLib.TTFont, and for every name
record except IDs 0 (copyright) and 7 (trademark), replace:
  Source Serif 4 Variable -> OpenFontSharp Test CFF2
  SourceSerif4Variable -> OpenFontSharpTestCFF2
  SourceSerif4Roman -> OpenFontSharpTestCFF2Roman
Encode each changed record with its name-record encoding and save as the
fixture. The fvar instance PostScript names are renamed as well.

fontTools reports 3 glyphs: .notdef, A and eacute; advances 640, 664 and 510;
default wght=400 and opsz=20. The tests compare the A and eacute drawing
callbacks to independent fontTools expectations. A library subset of .notdef and eacute was
independently loaded with fontTools 4.60.2: both glyphs' drawing commands,
advances and bearings, cmap, glyph count, table checksums and whole-font
checksum matched or validated. This is default-instance evidence only.

OpenFontSharp-Test-CFF2-Moves.otf is a synthetic derivative of the above
fixture, not a naturally occurring outline. With fontTools 4.60.2, set its A
CharString program to:
  [0, 0, 'rmoveto', 10, 0, 0, 10, 'rlineto', 5, 'hmoveto',
   10, 0, 0, 10, 'rlineto', 5, 'vmoveto', 10, 0, 0, 10, 'rlineto',
   5, 5, 'rmoveto', 10, 0, 0, 10, 'rlineto']
Set the eacute CharString program to an empty list and save. fontTools
RecordingPen reports four closed contours for A and no commands for eacute.
SHA-256: 9e9ddbac27fce8917d7b1ac712a1bbba4c01c27bc96d56363876bb2efbae660f
