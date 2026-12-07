using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using OpenFontSharp.Shaping;
using OpenFontSharp.Subsetting;
using OpenFontSharp.Tables;
using OpenFontSharp.Tests.Subsetting;

namespace OpenFontSharp.Tests;

public class SharedTypefaceRegressionTests
{
#if DEBUG
    [Fact]
    public async Task ParallelFontLoadsHaveDistinctGlyphDebugIds()
    {
        var fonts = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => FontFiles.Load(FontFiles.RobotoRegular))));
        var ids = fonts.SelectMany(face => Enumerable.Range(0, face.GlyphCount)
            .Select(i => face.GetGlyph((ushort)i))).Distinct().Select(glyph => glyph.dbugId).ToArray();
        Assert.Equal(ids.Length, ids.Distinct().Count());
    }
#endif

    [Fact]
    public async Task ConcurrentLookupsAndShapingMatchIndependentTypeface()
    {
        var reference = FontFiles.Load(FontFiles.RobotoRegular);
        var expected = Enumerable.Range(0, 4096).Select(reference.GetGlyphIndex).ToArray();
        var expectedShape = BasicLatinShaper.Shape(reference, "office AV", new ShapingOptions { EnableGposPositioning = true });
        var shared = FontFiles.Load(FontFiles.RobotoRegular);
        using var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            start.Wait();
            for (int i = 0; i < expected.Length; i++)
            {
                int codepoint = (i * 13 + worker * 17) % expected.Length;
                Assert.Equal(expected[codepoint], shared.GetGlyphIndex(codepoint));
                if (i % 200 == 0)
                {
                    var shaped = BasicLatinShaper.Shape(shared, "office AV", new ShapingOptions { EnableGposPositioning = true });
                    Assert.Equal(expectedShape.GlyphIds, shaped.GlyphIds);
                    Assert.Equal(expectedShape.Advances, shaped.Advances);
                    Assert.Equal(expectedShape.XOffsets, shaped.XOffsets);
                    Assert.Equal(expectedShape.YOffsets, shaped.YOffsets);
                }
            }
        })).ToArray();
        start.Set();
        await Task.WhenAll(tasks);
    }

    [Fact]
    public async Task ConcurrentCffNamesAndTrimRestoreStayConsistent()
    {
        var face = FontFiles.Load(FontFiles.GreatVibes);
        using var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            start.Wait();
            for (int i = 0; i < 50; i++)
            {
                Assert.Equal((ushort)65, face.GetGlyphIndexByName("Z.stroke"));
                Assert.Equal((ushort)65, face.GetGlyphByName("Z.stroke").GlyphIndex);
                Assert.Contains(face.GetGlyphNameIter(), p => p.glyphName == "Z.stroke" && p.glyphIndex == 65);
            }
        })).ToArray();
        start.Set();
        await Task.WhenAll(tasks);
        var ticket = face.TrimDown();
        Assert.NotNull(ticket);
        Assert.Equal((ushort)65, face.GetGlyphIndexByName("Z.stroke"));
        face.RestoreUp(ticket, new MemoryStream(FontFiles.Bytes(FontFiles.GreatVibes)));
        Assert.Equal((ushort)65, face.GetGlyphIndexByName("Z.stroke"));
    }

    [Fact]
    public async Task ConcurrentSvgColdReadsUseSafelyPublishedIndex()
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoRegular);
        byte[] fontBytes = AddOrReplaceTable(source, "SVG ", BuildSvgTable());
        var face = FontFiles.Load(fontBytes);
        using var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            start.Wait();
            for (int i = 0; i < 100; i++)
            {
                ushort glyph = (ushort)(1 + (i + worker) % 2);
                string expected = glyph == 1 ? "<svg>one</svg>" : "<svg>two</svg>";
                var output = new StringBuilder();
                face.ReadSvgContent(glyph, output);
                Assert.Equal(expected, output.ToString());
            }
        })).ToArray();
        start.Set();
        await Task.WhenAll(tasks);
    }

    [Theory]
    [InlineData("GPOS", FontTableGroups.AdvancedLayout)]
    [InlineData("STAT", FontTableGroups.Variation)]
    [InlineData("COLR", FontTableGroups.Color)]
    [InlineData("SVG ", FontTableGroups.Svg)]
    [InlineData("MATH", FontTableGroups.Math)]
    [InlineData("prep", FontTableGroups.Hinting)]
    [InlineData("vhea", FontTableGroups.VerticalMetrics)]
    public void OptionalGroupsCanBeSkippedWithoutSkippingRequiredFontData(string tableTag, FontTableGroups group)
    {
        byte[] invalidData = tableTag == "STAT" ? Enumerable.Repeat((byte)0xff, 32).ToArray() : [0];
        byte[] bytes = AddOrReplaceTable(FontFiles.Bytes(FontFiles.RobotoRegular), tableTag, invalidData);
        if (tableTag is "COLR" or "SVG " or "vhea" or "STAT")
            Assert.Throws<InvalidDataException>(() => FontFiles.Load(bytes));
        else if (tableTag == "MATH")
            Assert.Throws<OpenFontNotSupportedException>(() => FontFiles.Load(bytes));
        else if (tableTag == "prep")
            Assert.True(FontFiles.Load(bytes).HasPrepProgramBuffer);

        var options = new FontReadOptions { SkipTableGroups = group };
        using var stream = new MemoryStream(bytes);
        var face = new OpenFontReader().ReadWithOptions(stream, options);

        Assert.NotNull(face);
        Assert.True(face.WasTableSkipped(tableTag));
        Assert.False(face.WasTableSkipped("head"));
        Assert.True(face.GlyphCount > 0);
        Assert.NotEqual((ushort)0, face.GetGlyphIndex('A'));
        if (tableTag == "prep")
            Assert.False(face.HasPrepProgramBuffer);
    }

    [Fact]
    public void LegacyReadFlagsStillLoadAllTablesAndDefaultOptionsLoadAllGroups()
    {
        byte[] bytes = FontFiles.Bytes(FontFiles.RobotoRegular);
        Typeface face = FontFiles.Load(bytes);
        Assert.NotNull(face.GPOSTable);
        Assert.NotNull(face.GSUBTable);
        Assert.False(face.WasTableSkipped("GPOS"));
        Assert.False(face.WasTableSkipped("GSUB"));

        using var legacyStream = new MemoryStream(bytes);
        var legacyFace = new OpenFontReader().Read(legacyStream, 0, ReadFlags.AdvancedLayout);
        Assert.NotNull(legacyFace);
        Assert.NotNull(legacyFace.GPOSTable);
        Assert.False(legacyFace.WasTableSkipped("GPOS"));

        using var defaultOffsetStream = new MemoryStream(bytes);
        var defaultOffsetFace = new OpenFontReader().Read(defaultOffsetStream, default);
        Assert.NotNull(defaultOffsetFace);
        Assert.NotNull(defaultOffsetFace.GPOSTable);

        var defaultOptionsFace = ReadWithOptions(bytes, new FontReadOptions());
        Assert.NotNull(defaultOptionsFace.GPOSTable);
        Assert.NotNull(defaultOptionsFace.GSUBTable);
        Assert.False(defaultOptionsFace.WasTableSkipped("GPOS"));
    }

    [Theory]
    [InlineData(FontFiles.RobotoWoff)]
    [InlineData(FontFiles.RobotoWoff2)]
    public void SelectiveLoadingIsPreservedThroughWebFontDecoding(string fontPath)
    {
        var face = ReadWithOptions(FontFiles.Bytes(fontPath),
            new FontReadOptions { SkipTableGroups = FontTableGroups.AdvancedLayout });
        Assert.True(face.GlyphCount > 0);
        Assert.Null(face.GPOSTable);
        Assert.Null(face.GSUBTable);
        Assert.True(face.WasTableSkipped("GPOS"));
        Assert.True(face.WasTableSkipped("GSUB"));
    }

    [Fact]
    public void BasicShapingRemainsUsableWhenAdvancedLayoutIsSkipped()
    {
        var face = ReadWithOptions(FontFiles.Bytes(FontFiles.RobotoRegular),
            new FontReadOptions { SkipTableGroups = FontTableGroups.AdvancedLayout });
        var shaped = BasicLatinShaper.Shape(face, "office AV", new ShapingOptions { EnableGposPositioning = true });
        Assert.NotEmpty(shaped.GlyphIds);
        Assert.Equal(shaped.GlyphIds.Length, shaped.Advances.Length);
        Assert.True(face.WasTableSkipped("GSUB"));
        Assert.True(face.WasTableSkipped("GPOS"));
    }

    [Fact]
    public void AllOptionalGroupsCanBeSkippedTogether()
    {
        const FontTableGroups allGroups =
            FontTableGroups.AdvancedLayout |
            FontTableGroups.Variation |
            FontTableGroups.Color |
            FontTableGroups.Svg |
            FontTableGroups.Math |
            FontTableGroups.Hinting |
            FontTableGroups.VerticalMetrics;
        var face = ReadWithOptions(FontFiles.Bytes(FontFiles.RobotoRegular),
            new FontReadOptions { SkipTableGroups = allGroups });

        Assert.True(face.GlyphCount > 0);
        Assert.NotEqual((ushort)0, face.GetGlyphIndex('A'));
        Assert.True(face.GetAdvanceWidthFromGlyphIndex(face.GetGlyphIndex('A')) > 0);
        Assert.True(face.WasTableSkipped("GSUB"));
        Assert.True(face.WasTableSkipped("GPOS"));
        Assert.Null(face.GSUBTable);
        Assert.Null(face.GPOSTable);
    }

    [Fact]
    public void TrimRestoreDoesNotReloadSkippedHintingTables()
    {
        byte[] bytes = FontFiles.Bytes(FontFiles.RobotoRegular);
        Assert.True(FontFiles.Load(bytes).HasPrepProgramBuffer);
        var face = ReadWithOptions(bytes, new FontReadOptions { SkipTableGroups = FontTableGroups.Hinting });
        Assert.True(face.WasTableSkipped("prep"));
        Assert.False(face.HasPrepProgramBuffer);

        var ticket = face.TrimDown();
        Assert.NotNull(ticket);
        face.RestoreUp(ticket, new MemoryStream(bytes));

        Assert.False(face.IsTrimmed());
        Assert.True(face.WasTableSkipped("prep"));
        Assert.False(face.HasPrepProgramBuffer);
    }

    [Fact]
    public void VariableFontRemainsUsableWhenVariationTablesAreSkipped()
    {
        byte[] bytes = FontFiles.Bytes(FontFiles.ShantellVariable);
        Typeface full = FontFiles.Load(bytes);
        Typeface selective = ReadWithOptions(bytes,
            new FontReadOptions { SkipTableGroups = FontTableGroups.Variation });
        var tags = SfntInspector.Parse(bytes).Directory.Select(table => table.Tag).ToHashSet();

        Assert.Contains("fvar", tags);
        Assert.True(selective.WasTableSkipped("fvar"));
        Assert.Equal(full.GlyphCount, selective.GlyphCount);
        for (ushort glyphId = 0; glyphId < full.GlyphCount; glyphId++)
        {
            Assert.Equal(full.GetAdvanceWidthFromGlyphIndex(glyphId), selective.GetAdvanceWidthFromGlyphIndex(glyphId));
            Assert.Equal(full.GetGlyph(glyphId).GlyphPoints?.Length, selective.GetGlyph(glyphId).GlyphPoints?.Length);
        }
    }

    [Fact]
    public void SelectiveLoadingSupportsCollectionMemberOffsets()
    {
        byte[] collection = FontFiles.Bytes(FontFiles.RobotoCollection);
        var reader = new OpenFontReader();
        var preview = reader.ReadPreview(new MemoryStream(collection));
        Assert.NotNull(preview);
        var member = preview.GetMember(0);

        using var stream = new MemoryStream(collection);
        var face = reader.ReadWithOptions(stream,
            new FontReadOptions { SkipTableGroups = FontTableGroups.AdvancedLayout },
            member.ActualStreamOffset);

        Assert.NotNull(face);
        Assert.True(face.WasTableSkipped("GPOS"));
        Assert.Null(face.GPOSTable);
    }

    [Fact]
    public void ReadOptionsRejectUnknownTableGroupsAndInvalidTableTags()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ReadWithOptions(
            FontFiles.Bytes(FontFiles.RobotoRegular),
            new FontReadOptions { SkipTableGroups = (FontTableGroups)(1 << 12) }));

        var face = FontFiles.Load(FontFiles.RobotoRegular);
        Assert.Throws<ArgumentException>(() => face.WasTableSkipped("bad"));
        Assert.Throws<ArgumentNullException>(() => face.WasTableSkipped(null!));
    }

    [Fact]
    public void OriginalBytesAreDetachedFromTypefaceSubsetting()
    {
        var face = FontFiles.Load(FontFiles.RobotoRegular);
        var glyphs = new HashSet<ushort> { face.GetGlyphIndex('A') };
        var expected = FontSubsetter.Subset(face, glyphs, true);
        byte[] source = Assert.IsType<byte[]>(face.GetOriginalFontData());
        Array.Clear(source);
        var actual = FontSubsetter.Subset(face, glyphs, true);
        Assert.Equal(expected.FontData, actual.FontData);
        Assert.Equal(FontFiles.Bytes(FontFiles.RobotoRegular), face.GetOriginalFontData());
        var all = Enumerable.Range(0, face.GlyphCount).Select(i => (ushort)i).ToHashSet();
        var unchanged = FontSubsetter.Subset(face, all);
        Array.Clear(unchanged.FontData);
        Assert.Equal(FontFiles.Bytes(FontFiles.RobotoRegular), face.GetOriginalFontData());
    }

    [Fact]
    public void Format4ArrayAppliesDeltaAndRejectsBadRangeOffsets()
    {
        byte[] cmap = Format4Cmap();
        var face = FontFiles.Load(ReplaceTable(FontFiles.Bytes(FontFiles.RobotoRegular), "cmap", cmap));
        Assert.Equal((ushort)7, face.GetGlyphIndex('A'));
        Assert.Equal((ushort)0, face.GetGlyphIndex('B'));
        Assert.Equal((ushort)1, face.GetGlyphIndex('C'));
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(40), 0xfffe);
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(ReplaceTable(FontFiles.Bytes(FontFiles.RobotoRegular), "cmap", cmap)));
    }

    [Fact]
    public void Format4LengthMustFitItsCmapTable()
    {
        byte[] cmap = Format4Cmap();
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(14), (ushort)(cmap.Length - 10));
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(ReplaceTable(FontFiles.Bytes(FontFiles.RobotoRegular), "cmap", cmap)));
    }

    [Fact]
    public void Format4SubtableCanEndExactlyAtEndOfStream()
    {
        byte[] cmap = Format4Cmap();
        var type = typeof(Typeface).Assembly.GetType("OpenFontSharp.Tables.TableHeader")!;
        var header = Activator.CreateInstance(type, ["cmap", 0u, 0u, (uint)cmap.Length])!;
        var table = new Cmap();
        typeof(TableEntry).GetProperty("Header", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(table, header);
        using var stream = new MemoryStream(cmap);
        var readerType = typeof(Typeface).Assembly.GetType("OpenFontSharp.ByteOrderSwappingBinaryReader")!;
        using var reader = (BinaryReader)Activator.CreateInstance(readerType, stream)!;
        typeof(Cmap).GetMethod("ReadContentFrom", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(table, [reader]);
        Assert.Equal((ushort)7, table.GetGlyphIndex('A', 0, out _));
    }

    [Fact]
    public void PostFormat2ResolvesReorderedAndRepeatedCustomNames()
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoRegular);
        int count = SfntInspector.Parse(source).NumGlyphs;
        var post = new byte[34 + 2 * count + 8];
        BinaryPrimitives.WriteUInt32BigEndian(post, 0x00020000);
        BinaryPrimitives.WriteUInt16BigEndian(post.AsSpan(32), (ushort)count);
        BinaryPrimitives.WriteUInt16BigEndian(post.AsSpan(36), 259);
        BinaryPrimitives.WriteUInt16BigEndian(post.AsSpan(38), 258);
        BinaryPrimitives.WriteUInt16BigEndian(post.AsSpan(40), 259);
        Encoding.ASCII.GetBytes("\u0003foo\u0003bar").CopyTo(post, 34 + 2 * count);
        var face = FontFiles.Load(ReplaceTable(source, "post", post));
        Assert.Equal(".notdef", face.GetGlyphName(0));
        Assert.Equal("bar", face.GetGlyphName(1));
        Assert.Equal("foo", face.GetGlyphName(2));
        Assert.Equal("bar", face.GetGlyphName(3));
        Parallel.For(0, 100, _ => Assert.Equal((ushort)2, face.GetGlyphIndexByName("foo")));
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(ReplaceTable(source, "post", post[..^1])));
    }

    [Theory]
    [InlineData("\u0C15")]
    [InlineData("\u0A15")]
    [InlineData("\u0D15")]
    public void IndicScriptsWarnWhenShapingIsUnsupported(string text)
    {
        Assert.True(ScriptDetector.RequiresComplexShaping(text));
        Assert.True(BasicLatinShaper.Shape(FontFiles.Load(FontFiles.RobotoRegular), text).RequiresComplexShaping);
    }

    private static byte[] Format4Cmap()
    {
        ushort[] words = [4, 38, 0, 4, 4, 1, 0, 0x43, 0xffff, 0, 0x41, 0xffff, 2, 1, 4, 0, 5, 0, 0xffff];
        byte[] cmap = new byte[12 + words.Length * 2];
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(4), 3);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(6), 1);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(8), 12);
        for (int i = 0; i < words.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(12 + i * 2), words[i]);
        return cmap;
    }

    private static byte[] ReplaceTable(byte[] source, string tag, byte[] replacement)
    {
        var font = SfntInspector.Parse(source);
        var writer = new TtfWriter(font.SfntVersion);
        foreach (var table in font.Directory)
            writer.AddTable(table.Tag, table.Tag == tag ? replacement : font.Bytes(table.Tag));
        return writer.Build();
    }

    private static byte[] AddOrReplaceTable(byte[] source, string tag, byte[] replacement)
    {
        var font = SfntInspector.Parse(source);
        var writer = new TtfWriter(font.SfntVersion);
        bool found = false;
        foreach (var table in font.Directory)
        {
            if (table.Tag == tag)
            {
                writer.AddTable(tag, replacement);
                found = true;
            }
            else
            {
                writer.AddTable(table.Tag, font.Bytes(table.Tag));
            }
        }
        if (!found)
            writer.AddTable(tag, replacement);
        return writer.Build();
    }

    private static byte[] BuildSvgTable()
    {
        byte[] firstDocument = Encoding.UTF8.GetBytes("<svg>one</svg>");
        byte[] secondDocument = Encoding.UTF8.GetBytes("<svg>two</svg>");
        const int documentIndexOffset = 10;
        const int documentOffset = 26;
        byte[] table = new byte[documentIndexOffset + documentOffset + firstDocument.Length + secondDocument.Length];
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(2), documentIndexOffset);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(documentIndexOffset), 2);
        WriteSvgEntry(table.AsSpan(documentIndexOffset + 2), 1, documentOffset, firstDocument.Length);
        WriteSvgEntry(table.AsSpan(documentIndexOffset + 14), 2, documentOffset + firstDocument.Length, secondDocument.Length);
        firstDocument.CopyTo(table, documentIndexOffset + documentOffset);
        secondDocument.CopyTo(table, documentIndexOffset + documentOffset + firstDocument.Length);
        return table;
    }

    private static void WriteSvgEntry(Span<byte> entry, ushort glyphId, int offset, int length)
    {
        BinaryPrimitives.WriteUInt16BigEndian(entry, glyphId);
        BinaryPrimitives.WriteUInt16BigEndian(entry[2..], glyphId);
        BinaryPrimitives.WriteUInt32BigEndian(entry[4..], (uint)offset);
        BinaryPrimitives.WriteUInt32BigEndian(entry[8..], (uint)length);
    }

    private static Typeface ReadWithOptions(byte[] bytes, FontReadOptions options)
    {
        using var stream = new MemoryStream(bytes);
        return new OpenFontReader().ReadWithOptions(stream, options)
            ?? throw new InvalidOperationException("The font could not be read.");
    }
}
