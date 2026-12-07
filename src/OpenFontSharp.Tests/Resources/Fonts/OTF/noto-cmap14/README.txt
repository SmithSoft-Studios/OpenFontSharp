OpenFontSharp-Cmap14-Reference.otf is a test-only, renamed subset of Noto Sans
CJK JP Regular, version 2.004, from:
https://github.com/notofonts/noto-cjk/blob/f8d157532fbfaeda587e826d4cd5b21a49186f7c/Sans/OTF/Japanese/NotoSansCJKjp-Regular.otf

Original SHA-256: 68a3fc98800b2a27b371f2fb79991daf3633bd89309d4ffaa6946fd587f375b5
Fixture SHA-256:  46f53a537d4247be6538535408dba8a680a9cae38b761026e3aa315d33c7590d
The font is licensed under SIL OFL 1.1; see LICENSE.txt. Copyright notices are
retained in the font. This is a modified font, not a production font.

Generated using fontTools 4.60.2:
python -m fontTools.subset NotoSansCJKjp-Regular.otf --output-file=subset.otf --unicodes=U+3001,U+3002,U+4FAE,U+5026,U+3402,U+FE00,U+FE01,U+E0100 --layout-features= --no-hinting --notdef-outline
python rename_fixture.py subset.otf OpenFontSharp-Cmap14-Reference.otf

The fixture has 10 glyphs and eight variation sequences: four default and four
non-default mappings across selectors U+FE00, U+FE01 and U+E0100. Expected glyph
IDs in UnicodeCmapSelectionTests were independently extracted using opentype.js
2.0.0. FontTools compared all ten outlines and horizontal metrics and all eight
variation mappings to the original, and verified all 15 table checksums and
the whole-font checksum.
