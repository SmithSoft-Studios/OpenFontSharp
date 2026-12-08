OpenFontSharp-Noto-Flags.ttf is a modified subset of Google Noto Color Emoji
Flags, licensed under SIL OFL 1.1; see OFL.txt. Its source is:
https://github.com/googlefonts/noto-emoji/blob/99701e07d3d1fe1bdbcdb14964547f0fd592966f/2D/fonts/NotoColorEmoji-flagsonly.ttf
Source SHA-256: 6d3b266ee9631119cd6fea9eea7ea2226874a441532e18908c5b839322f3c5dd
Fixture SHA-256: 31f7ce3f9725d816e2874fd743f2b9350b7ae590664e6018d757393ae5855884

Generated with fontTools 4.60.2:
python -m fontTools.subset NotoColorEmoji-flagsonly.ttf --unicodes=U+1F1FA,U+1F1F8 --notdef-glyph --name-IDs='*' --output-file=intermediate.ttf
Then load intermediate.ttf with fontTools.ttLib.TTFont, and for every name
record except IDs 0 and 7, replace:
  Noto Color Emoji Flags -> OpenFontSharp Bitmap Test
  NotoColorEmojiFlags -> OpenFontSharpBitmapTest
Encode each changed record with its name-record encoding and save as the
fixture. Copyright and trademark records are unchanged.

fontTools reports 6 glyphs, one 109x109 32-bit strike, CBLC index format 1,
and CBDT image format 17. All five image payloads are PNGs and their SHA-256
hashes and metrics are checked in BitmapTableTests. The two directly mapped
regional-indicator PNGs were also compared byte-for-byte to the source.
This tests encoded image data, not decoding, rendering, or EBLC/EBDT.
