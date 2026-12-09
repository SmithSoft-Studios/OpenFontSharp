using System.Buffers.Binary;
using OpenFontSharp.Subsetting;
using OpenFontSharp.Tests.Subsetting;

namespace OpenFontSharp.Tests;

public class SfntHostileInputTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidHeadMagicIsRejected(bool align)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int head = TableOffset(font, "head"u8);
        font[head + 12] ^= 1;

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Read(font, align));
        Assert.Contains("magic", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DuplicateSfntTagsAreRejectedByReadAndPreview()
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        font.AsSpan(12, 4).CopyTo(font.AsSpan(28, 4));

        Assert.Throws<InvalidDataException>(() => FontFiles.Load(font));
        Assert.Throws<InvalidDataException>(() => new OpenFontReader().ReadPreview(new MemoryStream(font)));
    }

    [Fact]
    public void DuplicateWoffTagsAreRejected()
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoWoff);
        font.AsSpan(44, 4).CopyTo(font.AsSpan(64, 4));

        Assert.Throws<InvalidDataException>(() => FontFiles.Load(font));
    }

    [Fact]
    public void WoffWithNoTablesIsRejectedBeforeBuild()
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoWoff);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(12), 0);

        Assert.Throws<InvalidDataException>(() => SfntContainers.DecodeWoff(font));
        Assert.IsType<InvalidDataException>(Assert.Throws<NotSupportedException>(() => FontSubsetter.Subset(font, new HashSet<ushort> { 1 })).InnerException);
    }

    [Theory]
    [InlineData(0xFFFFFFFFu)]
    [InlineData(0x80000000u)]
    [InlineData(0x7FFFFFFFu)]
    public void WoffTableLengthOverflowIsRejected(uint originalLength)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoWoff);
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(44 + 12), originalLength);

        Assert.Throws<InvalidDataException>(() => SfntContainers.DecodeWoff(font));
    }

    [Fact]
    public void WoffTableOffsetAndCompressedLengthOverflowIsRejected()
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoWoff);
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(44 + 4), 0xFFFFFFFFu);
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(44 + 8), 0xFFFFFFFFu);
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(44 + 12), 0xFFFFFFFFu);

        Assert.Throws<InvalidDataException>(() => SfntContainers.DecodeWoff(font));
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(font));
    }

    [Fact]
    public void UnmodifiedWoffStillDecodesAndSubsets()
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoWoff);

        Assert.NotEmpty(SfntContainers.DecodeWoff(font));
        Typeface face = FontFiles.Load(font);
        Assert.True(face.GlyphCount > 0);
        Assert.NotEmpty(FontSubsetter.Subset(font, new HashSet<ushort> { 1, 2 }).FontData);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingHorizontalMetricsAreRejected(bool align)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int record = TableRecord(font, "hmtx"u8);
        "xmtx"u8.CopyTo(font.AsSpan(record, 4));

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Read(font, align));
        Assert.Contains("hmtx", error.Message);
    }

    [Fact]
    public void HorizontalMetricGlyphIndexPastGlyphCountIsRejected()
    {
        Typeface face = FontFiles.Load(FontFiles.RobotoRegular);

        InvalidDataException error = Assert.Throws<InvalidDataException>(
            () => face.GetAdvanceWidthFromGlyphIndex((ushort)face.GlyphCount));

        Assert.Contains("glyph index", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingCffHorizontalMetricsAreRejectedByDefaultRead()
    {
        byte[] font = FontFiles.Bytes(FontFiles.GreatVibes);
        int record = TableRecord(font, "hmtx"u8);
        "xmtx"u8.CopyTo(font.AsSpan(record, 4));

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => FontFiles.Load(font));
        Assert.Contains("hmtx", error.Message);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 65535)]
    [InlineData(true, 0)]
    [InlineData(true, 65535)]
    public void InvalidHorizontalMetricCountsAreRejected(bool align, ushort count)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int hhea = TableOffset(font, "hhea"u8);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(hhea + 34), count);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Read(font, align));
        Assert.Contains("count", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 4)]
    [InlineData(true, 0)]
    [InlineData(true, 4)]
    public void ShortHorizontalMetricsCannotReadIntoTheNextTable(bool align, uint length)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int record = TableRecord(font, "hmtx"u8);
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(record + 12), length);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Read(font, align));
        Assert.Contains("truncated", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingLastHorizontalMetricByteIsRejected(bool align)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int record = TableRecord(font, "hmtx"u8);
        uint length = BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 12));
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(record + 12), length - 1);

        Assert.Throws<InvalidDataException>(() => Read(font, align));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ValidMetricCountBoundariesLoadAndSubset(bool align, bool oneMetric)
    {
        byte[] original = FontFiles.Bytes(FontFiles.RobotoRegular);
        Typeface source = FontFiles.Load(original);
        var sfnt = SfntInspector.Parse(original);
        int count = oneMetric ? 1 : source.GlyphCount;
        byte[] hhea = sfnt.Bytes("hhea");
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), (ushort)count);
        byte[] hmtx = new byte[count * 4 + (source.GlyphCount - count) * 2];
        for (ushort i = 0; i < source.GlyphCount; i++)
        {
            if (i < count)
            {
                BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(i * 4), source.GetAdvanceWidthFromGlyphIndex(i));
                BinaryPrimitives.WriteInt16BigEndian(hmtx.AsSpan(i * 4 + 2), source.GetLeftSideBearing(i));
            }
            else
                BinaryPrimitives.WriteInt16BigEndian(hmtx.AsSpan(count * 4 + (i - count) * 2), source.GetLeftSideBearing(i));
        }

        var writer = new TtfWriter();
        foreach (var table in sfnt.Directory)
            writer.AddTable(table.Tag, table.Tag == "hhea" ? hhea : table.Tag == "hmtx" ? hmtx : sfnt.Bytes(table.Tag));
        Typeface face = Read(writer.Build(), align);
        for (ushort i = 0; i < face.GlyphCount; i++)
        {
            Assert.Equal(source.GetAdvanceWidthFromGlyphIndex(oneMetric ? (ushort)0 : i), face.GetAdvanceWidthFromGlyphIndex(i));
            Assert.Equal(source.GetLeftSideBearing(i), face.GetLeftSideBearing(i));
        }

        var subset = FontSubsetter.Subset(face, new HashSet<ushort> { 0, 1, 2 });
        Typeface subsetFace = FontFiles.Load(subset.FontData);
        Assert.Equal(3, subset.GlyphIdMap.Count);
        foreach (var mapping in subset.GlyphIdMap)
        {
            Assert.Equal(face.GetAdvanceWidthFromGlyphIndex(mapping.Key), subsetFace.GetAdvanceWidthFromGlyphIndex(mapping.Value));
            Assert.Equal(face.GetLeftSideBearing(mapping.Key), subsetFace.GetLeftSideBearing(mapping.Value));
        }
    }

    private static Typeface Read(byte[] font, bool align) =>
        new OpenFontReader().ReadWithOptions(new MemoryStream(font), new FontReadOptions { AlignCompositePoints = align })
        ?? throw new InvalidOperationException("The font could not be decoded.");

    private static int TableOffset(byte[] font, ReadOnlySpan<byte> tag) =>
        checked((int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(TableRecord(font, tag) + 8)));

    private static int TableRecord(byte[] font, ReadOnlySpan<byte> tag)
    {
        int count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (int i = 0; i < count; i++)
        {
            int record = 12 + i * 16;
            if (font.AsSpan(record, 4).SequenceEqual(tag))
                return record;
        }
        throw new InvalidOperationException("Table not found.");
    }
}
