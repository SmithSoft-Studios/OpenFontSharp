using System.Buffers.Binary;
using OpenFontSharp.Shaping;
using OpenFontSharp.Subsetting;
using OpenFontSharp.Tests.Subsetting;

namespace OpenFontSharp.Tests;

public class UnicodeCmapSelectionTests
{
    [Theory]
    [InlineData(CharacterMapMode.Legacy)]
    [InlineData(CharacterMapMode.Unicode)]
    public void RealFontVariationSequencesMatchIndependentReference(CharacterMapMode mode)
    {
        var face = new OpenFontReader().ReadWithOptions(new MemoryStream(FontFiles.Bytes(FontFiles.Cmap14)),
            new FontReadOptions { CharacterMapMode = mode })!;
        (int Codepoint, int Selector, ushort Glyph)[] mappings =
        [
            (0x3001, 0xfe00, 1),
            (0x3002, 0xfe00, 2),
            (0x4fae, 0xfe00, 6),
            (0x3001, 0xfe01, 8),
            (0x3002, 0xfe01, 9),
            (0x3402, 0xe0100, 3),
            (0x4fae, 0xe0100, 4),
            (0x5026, 0xe0100, 7)
        ];
        foreach (var (codepoint, selector, glyph) in mappings)
        {
            Assert.Equal(glyph, face.GetGlyphIndex(codepoint, selector, out bool consumed));
            Assert.True(consumed);
        }
        Assert.Equal((ushort)1, face.GetGlyphIndex(0x3001, 0xfe02, out bool ignored));
        Assert.False(ignored);
    }

    [Theory]
    [InlineData(CharacterMapMode.Legacy)]
    [InlineData(CharacterMapMode.Unicode)]
    public void RealFontVariationSubtableRejectsTruncatedDeclaredLength(CharacterMapMode mode)
    {
        byte[] source = FontFiles.Bytes(FontFiles.Cmap14);
        byte[] cmap = SfntInspector.Parse(source).Bytes("cmap");
        int count = BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(2));
        int offset = -1;
        for (int i = 0; i < count; i++)
        {
            int record = 4 + i * 8;
            if (BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(record)) == 0 &&
                BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(record + 2)) == 5)
                offset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(cmap.AsSpan(record + 4)));
        }
        Assert.True(offset >= 0);
        Assert.Equal(14, BinaryPrimitives.ReadUInt16BigEndian(cmap.AsSpan(offset)));
        Write32(cmap, offset + 2, 10);
        byte[] malformed = ReplaceCmap(cmap, source);
        Assert.Throws<InvalidDataException>(() => new OpenFontReader().ReadWithOptions(
            new MemoryStream(malformed), new FontReadOptions { CharacterMapMode = mode }));
    }

    [Theory]
    [InlineData(FontFiles.GreatVibes)]
    [InlineData(FontFiles.GreatVibesWoff)]
    public void UnicodeModeDoesNotUseMacintoshCodesForMissingUnicodeCharacters(string path)
    {
        byte[] source = FontFiles.Bytes(path);
        var legacy = FontFiles.Load(source);
        var strict = ReadUnicode(source);

        Assert.Equal((ushort)104, legacy.GetGlyphIndex(0x80));
        Assert.Equal((ushort)1, legacy.GetGlyphIndex(9));
        Assert.NotEqual((ushort)0, legacy.GetGlyphIndex(13));
        Assert.Equal((ushort)104, new OpenFontReader().ReadWithOptions(
            new MemoryStream(source), new FontReadOptions())!.GetGlyphIndex(0x80));
        Assert.Equal((ushort)0, strict.GetGlyphIndex(0x80));
        Assert.Equal((ushort)0, strict.GetGlyphIndex(9));
        Assert.Equal((ushort)0, strict.GetGlyphIndex(13));
        Assert.Equal((ushort)104, strict.GetGlyphIndex(0x00c4));
        Assert.Equal(legacy.GetGlyphIndex('A'), strict.GetGlyphIndex('A'));
    }

    [Fact]
    public void UnicodeModeUsesFullRepertoireAndDoesNotCombineOtherEncodings()
    {
        byte[] bytes = ReplaceCmap(BuildCmap(
            (0, 4, Format12()),
            (0, 5, Format14()),
            (1, 0, Format6()),
            (3, 1, Format4())));
        var legacy = FontFiles.Load(bytes);
        var strict = ReadUnicode(bytes);

        Assert.Equal((ushort)9, legacy.GetGlyphIndex('C'));
        Assert.Equal((ushort)0, strict.GetGlyphIndex('C'));
        Assert.Equal((ushort)7, strict.GetGlyphIndex('A'));
        Assert.Equal((ushort)11, strict.GetGlyphIndex('B'));
        Assert.Equal((ushort)8, strict.GetGlyphIndex(0x10000));
        Assert.Equal((ushort)0, strict.GetGlyphIndex(-1));
        Assert.Equal((ushort)0, strict.GetGlyphIndex(0x110000));
        Assert.Equal((ushort)0, strict.GetGlyphIndex(0xd800));

        Assert.Equal((ushort)10, strict.GetGlyphIndex('A', 0xfe0f, out bool consumed));
        Assert.True(consumed);
        Assert.Equal((ushort)11, strict.GetGlyphIndex('B', 0xfe0f, out consumed));
        Assert.True(consumed);
        Assert.Equal((ushort)7, strict.GetGlyphIndex('A', 0, out consumed));
        Assert.False(consumed);
        Assert.Equal((ushort)7, strict.GetGlyphIndex('A', 0xfe0e, out consumed));
        Assert.False(consumed);
    }

    [Fact]
    public void UnicodeModeIgnoresVariationTablesWithNonUnicodeEncoding()
    {
        byte[] bytes = ReplaceCmap(BuildCmap((1, 0, Format14()), (3, 1, Format4())));
        var legacy = FontFiles.Load(bytes);
        var strict = ReadUnicode(bytes);
        Assert.Equal((ushort)10, legacy.GetGlyphIndex('A', 0xfe0f, out bool consumed));
        Assert.True(consumed);
        Assert.Equal((ushort)7, strict.GetGlyphIndex('A', 0xfe0f, out consumed));
        Assert.False(consumed);
    }

    [Fact]
    public void UnicodeModeRejectsFontsWithoutUnicodeCmap()
    {
        byte[] bytes = ReplaceCmap(BuildCmap((1, 0, Format6())));
        Assert.Equal((ushort)9, FontFiles.Load(bytes).GetGlyphIndex('C'));
        Assert.Throws<OpenFontNotSupportedException>(() => ReadUnicode(bytes));
    }

    [Fact]
    public void UnicodeModeRejectsUnsupportedPreferredCmapFormat()
    {
        byte[] bytes = ReplaceCmap(BuildCmap((0, 6, Format13()), (3, 1, Format4())));
        Assert.Throws<OpenFontNotSupportedException>(() => ReadUnicode(bytes));
    }

    [Fact]
    public void InvalidModeAndMalformedCmapAreRejected()
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoRegular);
        Assert.Throws<ArgumentOutOfRangeException>(() => new OpenFontReader().ReadWithOptions(
            new MemoryStream(source), new FontReadOptions { CharacterMapMode = (CharacterMapMode)99 }));
        byte[] cmap = BuildCmap((3, 1, Format4()));
        Write32(cmap, 8, cmap.Length);
        Assert.Throws<InvalidDataException>(() => ReadUnicode(ReplaceCmap(cmap)));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(6, false)]
    [InlineData(6, true)]
    [InlineData(12, false)]
    [InlineData(12, true)]
    [InlineData(14, false)]
    [InlineData(14, true)]
    public void SubtableDeclaredLengthMustFitItsContent(int format, bool unicodeMode)
    {
        byte[] subtable = format switch
        {
            0 => new byte[262],
            6 => Format6(),
            12 => Format12(),
            14 => Format14(),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
        Write16(subtable, 0, format);
        if (format == 0) Write16(subtable, 2, 6);
        if (format == 6) Write16(subtable, 2, 10);
        if (format == 12) Write32(subtable, 4, subtable.Length + 4);
        if (format == 14) Write32(subtable, 2, 21);
        byte[] cmap = format == 14
            ? BuildCmap((0, 5, subtable), (3, 1, Format4()))
            : BuildCmap((0, format == 12 ? (ushort)4 : (ushort)3, subtable));
        byte[] font = ReplaceCmap(cmap);
        Assert.Throws<InvalidDataException>(() => Read(font, unicodeMode));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Format12RejectsInvalidGroups(int mutation)
    {
        byte[] subtable = Format12();
        if (mutation == 0) Write32(subtable, 20, 64);
        if (mutation == 1) Write32(subtable, 28, 65);
        if (mutation == 2) Write32(subtable, 44, 0x110000);
        byte[] font = ReplaceCmap(BuildCmap((0, 4, subtable)));
        Assert.Throws<InvalidDataException>(() => ReadUnicode(font));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Format14RejectsOutOfBoundsRecordsAndOffsets(int mutation)
    {
        byte[] subtable = Format14();
        if (mutation == 0) Write32(subtable, 6, 3);
        if (mutation == 1) Write32(subtable, 13, subtable.Length);
        if (mutation == 2) Write32(subtable, 21, 1000);
        if (mutation == 3) Write32(subtable, 13, 6);
        if (mutation == 4) Write32(subtable, 29, 1000);
        byte[] font = ReplaceCmap(BuildCmap((0, 5, subtable), (3, 1, Format4())));
        Assert.Throws<InvalidDataException>(() => ReadUnicode(font));
    }

    [Fact]
    public void Format14RejectsHugeCountsAndDuplicateEntries()
    {
        byte[] huge = Format14();
        BinaryPrimitives.WriteUInt32BigEndian(huge.AsSpan(6), uint.MaxValue);
        AssertInvalidVariationTable(huge);

        byte[] selectors = new byte[32];
        Write16(selectors, 0, 14);
        Write32(selectors, 2, selectors.Length);
        Write32(selectors, 6, 2);
        Write24(selectors, 10, 0xfe0f);
        Write24(selectors, 21, 0xfe0f);
        AssertInvalidVariationTable(selectors);

        byte[] mappings = new byte[35];
        Write16(mappings, 0, 14);
        Write32(mappings, 2, mappings.Length);
        Write32(mappings, 6, 1);
        Write24(mappings, 10, 0xfe0f);
        Write32(mappings, 17, 21);
        Write32(mappings, 21, 2);
        Write24(mappings, 25, 65);
        Write16(mappings, 28, 10);
        Write24(mappings, 30, 65);
        Write16(mappings, 33, 11);
        AssertInvalidVariationTable(mappings);
    }

    [Fact]
    public void Format14RejectsExcessiveSelectorRecordsBeforeParsing()
    {
        const int count = 4097;
        byte[] subtable = new byte[10 + count * 11];
        Write16(subtable, 0, 14);
        Write32(subtable, 2, subtable.Length);
        Write32(subtable, 6, count);
        for (int i = 0; i < count; i++)
            Write24(subtable, 10 + 11 * i, 0x10000 + i);
        AssertInvalidVariationTable(subtable);
    }

    [Fact]
    public void Format14RejectsExcessiveRangeRecordsBeforeParsing()
    {
        const int count = 0x110001;
        byte[] subtable = new byte[25 + count * 4];
        Write16(subtable, 0, 14);
        Write32(subtable, 2, subtable.Length);
        Write32(subtable, 6, 1);
        Write24(subtable, 10, 0xfe0f);
        Write32(subtable, 13, 21);
        Write32(subtable, 21, count);
        AssertInvalidVariationTable(subtable);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(14)]
    public void TruncatedSubtableHeaderIsRejected(int format)
    {
        byte[] subtable = new byte[2];
        Write16(subtable, 0, format);
        byte[] font = ReplaceCmap(BuildCmap((0, 3, subtable)));
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(font));
    }

    [Fact]
    public void Format6RejectsCharacterRangeOverflow()
    {
        byte[] subtable = Format6();
        Write16(subtable, 6, 0xffff);
        Write16(subtable, 8, 2);
        Array.Resize(ref subtable, 14);
        Write16(subtable, 2, 14);
        byte[] font = ReplaceCmap(BuildCmap((0, 3, subtable)));
        Assert.Throws<InvalidDataException>(() => ReadUnicode(font));
    }

    [Fact]
    public void ValidFormat0And6CmapsRemainUsable()
    {
        byte[] format0 = new byte[262];
        Write16(format0, 2, format0.Length);
        format0[6 + 65] = 7;
        var face0 = ReadUnicode(ReplaceCmap(BuildCmap((0, 3, format0))));
        var face6 = ReadUnicode(ReplaceCmap(BuildCmap((0, 3, Format6()))));
        Assert.Equal((ushort)7, face0.GetGlyphIndex('A'));
        Assert.Equal((ushort)9, face6.GetGlyphIndex('C'));
    }

    private static void AssertInvalidVariationTable(byte[] subtable)
    {
        byte[] font = ReplaceCmap(BuildCmap((0, 5, subtable), (3, 1, Format4())));
        Assert.Throws<InvalidDataException>(() => ReadUnicode(font));
    }

    [Fact]
    public async Task UnicodeModeWorksWithSelectiveLoadingShapingAndTrimRestore()
    {
        byte[] bytes = FontFiles.Bytes(FontFiles.GreatVibes);
        var strict = new OpenFontReader().ReadWithOptions(new MemoryStream(bytes),
            new FontReadOptions
            {
                CharacterMapMode = CharacterMapMode.Unicode,
                SkipTableGroups = FontTableGroups.AdvancedLayout
            })!;
        var roboto = new OpenFontReader().ReadWithOptions(new MemoryStream(FontFiles.Bytes(FontFiles.RobotoRegular)),
            new FontReadOptions { CharacterMapMode = CharacterMapMode.Unicode, SkipTableGroups = FontTableGroups.AdvancedLayout })!;
        Assert.True(roboto.WasTableSkipped("GSUB"));
        Assert.Equal(FontFiles.Load(FontFiles.RobotoRegular).GetGlyphIndex('A'), roboto.GetGlyphIndex('A'));
        using var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            start.Wait();
            for (int i = 0; i < 2048; i++)
            {
                int cp = (i * 13 + worker * 17) & 255;
                if (cp is >= 0x80 and <= 0x9f)
                    Assert.Equal((ushort)0, strict.GetGlyphIndex(cp));
                else
                    _ = strict.GetGlyphIndex(cp);
            }
        })).ToArray();
        start.Set();
        await Task.WhenAll(tasks);
        Assert.Equal(new ushort[] { 0, 104 }, BasicLatinShaper.Shape(strict, "\u0080\u00c4").GlyphIds);
        var ticket = strict.TrimDown();
        Assert.NotNull(ticket);
        Assert.Equal((ushort)0, strict.GetGlyphIndex(0x80));
        strict.RestoreUp(ticket, new MemoryStream(bytes));
        Assert.Equal(TrimMode.Restored, strict.GetTrimMode());
        Assert.Equal((ushort)0, strict.GetGlyphIndex(0x80));
        Assert.Equal((ushort)104, strict.GetGlyphIndex(0x00c4));
    }

    [Fact]
    public void UnicodeModeWorksForWoff2CollectionMembersAndSubsets()
    {
        var woff2 = ReadUnicode(FontFiles.Bytes(FontFiles.RobotoWoff2));
        var source = FontFiles.Load(FontFiles.RobotoRegular);
        Assert.Equal(source.GetGlyphIndex('A'), woff2.GetGlyphIndex('A'));
        byte[] collection = FontFiles.Bytes(FontFiles.RobotoCollection);
        var reader = new OpenFontReader();
        var preview = reader.ReadPreview(new MemoryStream(collection))!;
        int offset = preview.GetMember(0).ActualStreamOffset;
        var member = reader.ReadWithOptions(new MemoryStream(collection),
            new FontReadOptions { CharacterMapMode = CharacterMapMode.Unicode }, offset)!;
        Assert.Equal(source.GetGlyphIndex('A'), member.GetGlyphIndex('A'));

        var subset = FontSubsetter.Subset(woff2, new HashSet<ushort> { woff2.GetGlyphIndex('A') },
            includeUnicodeCmap: true);
        var reread = ReadUnicode(subset.FontData);
        Assert.Equal(subset.GlyphIdMap[woff2.GetGlyphIndex('A')], reread.GetGlyphIndex('A'));
    }

    private static Typeface ReadUnicode(byte[] bytes)
    {
        var options = new FontReadOptions { CharacterMapMode = CharacterMapMode.Unicode };
        return new OpenFontReader().ReadWithOptions(new MemoryStream(bytes), options)
            ?? throw new InvalidOperationException("Font could not be read.");
    }

    private static Typeface Read(byte[] bytes, bool unicodeMode) => unicodeMode
        ? ReadUnicode(bytes)
        : FontFiles.Load(bytes);

    private static byte[] ReplaceCmap(byte[] cmap, byte[]? font = null)
    {
        var source = SfntInspector.Parse(font ?? FontFiles.Bytes(FontFiles.RobotoRegular));
        var writer = new TtfWriter(source.SfntVersion);
        foreach (var table in source.Directory)
            writer.AddTable(table.Tag, table.Tag == "cmap" ? cmap : source.Bytes(table.Tag));
        return writer.Build();
    }

    private static byte[] BuildCmap(params (ushort Platform, ushort Encoding, byte[] Data)[] tables)
    {
        int offset = 4 + 8 * tables.Length;
        byte[] result = new byte[offset + tables.Sum(t => t.Data.Length)];
        Write16(result, 2, tables.Length);
        for (int i = 0; i < tables.Length; i++)
        {
            Write16(result, 4 + i * 8, tables[i].Platform);
            Write16(result, 6 + i * 8, tables[i].Encoding);
            Write32(result, 8 + i * 8, offset);
            tables[i].Data.CopyTo(result, offset);
            offset += tables[i].Data.Length;
        }
        return result;
    }

    private static byte[] Format4()
    {
        ushort[] words = [4, 32, 0, 4, 4, 1, 0, 65, 0xffff, 0, 65, 0xffff, 65478, 1, 0, 0];
        byte[] result = new byte[words.Length * 2];
        for (int i = 0; i < words.Length; i++) Write16(result, i * 2, words[i]);
        return result;
    }

    private static byte[] Format6()
    {
        ushort[] words = [6, 12, 0, 67, 1, 9];
        byte[] result = new byte[words.Length * 2];
        for (int i = 0; i < words.Length; i++) Write16(result, i * 2, words[i]);
        return result;
    }

    private static byte[] Format12()
    {
        byte[] result = new byte[52];
        Write16(result, 0, 12);
        Write32(result, 4, result.Length);
        Write32(result, 12, 3);
        Write32(result, 16, 65);
        Write32(result, 20, 65);
        Write32(result, 24, 7);
        Write32(result, 28, 66);
        Write32(result, 32, 66);
        Write32(result, 36, 11);
        Write32(result, 40, 0x10000);
        Write32(result, 44, 0x10000);
        Write32(result, 48, 8);
        return result;
    }

    private static byte[] Format14()
    {
        byte[] result = new byte[38];
        Write16(result, 0, 14);
        Write32(result, 2, result.Length);
        Write32(result, 6, 1);
        Write24(result, 10, 0xfe0f);
        Write32(result, 13, 21);
        Write32(result, 17, 29);
        Write32(result, 21, 1);
        Write24(result, 25, 66);
        Write32(result, 29, 1);
        Write24(result, 33, 65);
        Write16(result, 36, 10);
        return result;
    }

    private static byte[] Format13()
    {
        byte[] result = new byte[28];
        Write16(result, 0, 13);
        Write32(result, 4, result.Length);
        Write32(result, 12, 1);
        Write32(result, 16, 65);
        Write32(result, 20, 65);
        Write32(result, 24, 7);
        return result;
    }

    private static void Write16(byte[] data, int offset, int value) =>
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), checked((ushort)value));

    private static void Write24(byte[] data, int offset, int value)
    {
        data[offset] = (byte)(value >> 16);
        data[offset + 1] = (byte)(value >> 8);
        data[offset + 2] = (byte)value;
    }

    private static void Write32(byte[] data, int offset, int value) =>
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset), checked((uint)value));
}
