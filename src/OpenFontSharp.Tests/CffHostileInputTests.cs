using OpenFontSharp.Subsetting;
using OpenFontSharp.Tests.Subsetting;

namespace OpenFontSharp.Tests;

/// <summary>
/// Malformed CFF input found by coverage-guided fuzzing. These cases must
/// throw <see cref="InvalidDataException"/> in both Debug and Release.
/// </summary>
public class CffHostileInputTests
{
    [Fact]
    public void GreatVibesStillLoads()
    {
        Typeface face = FontFiles.Load(FontFiles.GreatVibes);

        Assert.True(face.GlyphCount > 1);
        Assert.NotNull(face.GetGlyph(1));
    }

    [Fact]
    public void SyntheticNameKeyedCffLoads()
    {
        Typeface face = Load(Cff([[EndChar], [EndChar]]));

        Assert.Equal(2, face.GlyphCount);
    }

    [Fact]
    public void TenLevelSubroutineChainLoads()
    {
        var subrs = new byte[10][];
        for (int i = 0; i < 9; i++)
            subrs[i] = [(byte)(i + 1 + 32), CallGSubr];
        subrs[9] = [Return];

        Typeface face = Load(Cff([[32, CallGSubr, EndChar]], subrs));

        Assert.Equal(1, face.GlyphCount);
    }

    [Fact]
    public void SubroutineNestingBeyondTenIsRejected()
    {
        byte[] cff = Cff([[32, CallGSubr, EndChar]], [[32, CallGSubr]]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Load(cff));

        Assert.Contains("nesting", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SubroutineNumberOutsideIndexIsRejected()
    {
        byte[] cff = Cff([[33, CallGSubr, EndChar]], [[Return]]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Load(cff));

        Assert.Contains("subroutine", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SubroutineCallWithoutOperandIsRejected()
    {
        byte[] cff = Cff([[CallGSubr]], [[Return]]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Load(cff));

        Assert.Contains("operand", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TruncatedCharStringIsRejected()
    {
        byte[] cff = Cff([[28, EndChar]]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Load(cff));

        Assert.Contains("truncated", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NegativeIndexLengthIsRejected()
    {
        byte[] cff = Cff([[EndChar]], stringIndex: [0, 1, 1, 2, 1]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Load(cff));

        Assert.Contains("INDEX", error.Message);
    }

    [Fact]
    public void IndexOffsetSizeOutsideOneToFourIsRejected()
    {
        byte[] cff = Cff([[EndChar]], stringIndex: [0, 1, 0]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Load(cff));

        Assert.Contains("offset size", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void IndexExtendingPastFontDataIsRejected()
    {
        byte[] cff = Cff([[EndChar]], stringIndex: [0, 1, 2, 0, 1, 0xFF, 0xFF]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Load(cff));

        Assert.Contains("beyond", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void IndexExtendingPastCffTableIsRejected()
    {
        byte[] cff = Cff([[EndChar]], stringIndex: [0, 1, 2, 0, 1, 0, 200]);
        byte[] font = OpenType(cff, glyphCount: 1);
        Assert.True(font.Length > 200);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => FontFiles.Load(font));

        Assert.Contains("CFF table", error.Message);
    }

    [Fact]
    public void CharsetRangePastGlyphCountIsRejected()
    {
        byte[] cff = Cff([[EndChar], [EndChar]], charset: [1, 0, 1, 10]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Load(cff));

        Assert.Contains("charset", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnknownTopDictOperatorIsIgnored()
    {
        Typeface face = Load(Cff([[EndChar], [EndChar]], topExtra: [12, 255]));

        Assert.Equal(2, face.GlyphCount);
    }

    [Fact]
    public void FontBBoxWithTooFewOperandsIsRejected()
    {
        byte[] cff = Cff([[EndChar]], topExtra: [139, 5]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Load(cff));

        Assert.Contains("operand", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EmptyCharStringsIndexIsRejected()
    {
        byte[] cff = Cff([]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Load(cff));

        Assert.Contains("CharStrings", error.Message);
    }

    [Fact]
    public void NegativeStringIdIsRejected()
    {
        byte[] cff = Cff([[EndChar]], topExtra: [28, 255, 255, 0]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Load(cff));

        Assert.Contains("String ID", error.Message);
    }

    const byte EndChar = 14;
    const byte CallGSubr = 29;
    const byte Return = 11;

    static Typeface Load(byte[] cff)
    {
        int glyphCount = 1;
        return FontFiles.Load(OpenType(cff, glyphCount));
    }

    static byte[] Cff(
        byte[][] charStrings,
        byte[][]? globalSubrs = null,
        byte[]? charset = null,
        byte[]? topExtra = null,
        byte[]? stringIndex = null)
    {
        byte[] header = [1, 0, 4, 1];
        byte[] name = [0, 1, 1, 1, 2, (byte)'T'];
        byte[] strings = stringIndex ?? [0, 0];
        byte[] globals = WriteIndex(globalSubrs ?? []);
        byte[] glyphs = charset ?? Charset(Math.Max(charStrings.Length, 1));
        byte[] charIndex = WriteIndex(charStrings);
        byte[] Top(int charsetOffset, int charStringsOffset) =>
        [
            .. Long(charsetOffset), 15,
            .. Long(charStringsOffset), 17,
            .. topExtra ?? [],
        ];

        int topIndexLength = IndexLength(Top(0, 0).Length);
        int charsetOffset = header.Length + name.Length + topIndexLength + strings.Length + globals.Length;
        int charStringsOffset = charsetOffset + glyphs.Length;
        byte[] top = Top(charsetOffset, charStringsOffset);
        if (WriteIndex([top]).Length != topIndexLength)
            throw new InvalidOperationException("The synthetic Top DICT changed size.");

        return
        [
            .. header, .. name, .. WriteIndex([top]), .. strings, .. globals, .. glyphs, .. charIndex,
        ];
    }

    static byte[] Charset(int glyphCount)
    {
        if (glyphCount <= 1)
            return [0];

        var charset = new byte[1 + ((glyphCount - 1) * 2)];
        for (int glyph = 1; glyph < glyphCount; glyph++)
            charset[1 + ((glyph - 1) * 2) + 1] = (byte)glyph;
        return charset;
    }

    static byte[] OpenType(byte[] cff, int glyphCount)
    {
        var writer = new TtfWriter(TtfWriter.CffVersion);
        var head = new byte[54];
        head[12] = 0x5F;
        head[13] = 0x0F;
        head[14] = 0x3C;
        head[15] = 0xF5;
        head[18] = 3;
        head[19] = 0xE8;
        writer.AddTable("head", head);
        writer.AddTable("OS/2", new byte[78]);

        var hhea = new byte[36];
        hhea[34] = (byte)(glyphCount >> 8);
        hhea[35] = (byte)glyphCount;
        writer.AddTable("hhea", hhea);
        writer.AddTable("maxp", [0, 0, 0x50, 0, (byte)(glyphCount >> 8), (byte)glyphCount]);
        writer.AddTable("hmtx", new byte[glyphCount * 4]);
        writer.AddTable("cmap",
        [
            0, 0, 0, 1, 0, 3, 0, 1, 0, 0, 0, 12,
            0, 4, 0, 24, 0, 0, 0, 2, 0, 2, 0, 0, 0, 0,
            255, 255, 0, 0, 255, 255, 0, 1, 0, 0, 0, 0,
        ]);
        writer.AddTable("name", [0, 0, 0, 0, 0, 6]);
        writer.AddTable("post", new byte[32]);
        writer.AddTable("CFF ", cff);
        return writer.Build();
    }

    static byte[] WriteIndex(IReadOnlyList<byte[]> items)
    {
        if (items.Count == 0)
            return [0, 0];

        int dataLength = 0;
        foreach (byte[] item in items)
            dataLength += item.Length;
        int offSize = dataLength + 1 <= 255 ? 1 : 2;
        using var output = new MemoryStream();
        output.WriteByte(0);
        output.WriteByte((byte)items.Count);
        output.WriteByte((byte)offSize);
        int next = 1;
        for (int i = 0; i <= items.Count; i++)
        {
            if (offSize == 2)
                output.WriteByte((byte)(next >> 8));
            output.WriteByte((byte)next);
            if (i < items.Count)
                next += items[i].Length;
        }
        foreach (byte[] item in items)
            output.Write(item);
        return output.ToArray();
    }

    static int IndexLength(int itemLength) => 5 + itemLength;

    static byte[] Long(int value) => [29, (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
}
