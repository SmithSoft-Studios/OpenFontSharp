using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection;
using OpenFontSharp.Subsetting;

namespace OpenFontSharp.Tests.Subsetting;

public class GvarReaderTests
{
    private const string ReferencePath = "TTF/reem-kufi-gvar/OpenFontSharp-Gvar-Test.fonttools.gz";
    private static readonly FieldInfo OnCurveField = typeof(GlyphPointF).GetField(
        "onCurve", BindingFlags.Instance | BindingFlags.NonPublic)!;

    [Fact]
    public void ReadsRealVariableFontWithEmptyGlyphRangesAgainstFontTools()
    {
        byte[] font = FontFiles.Bytes(FontFiles.GvarEmptyRanges);
        Typeface face = FontFiles.Load(font);

        Assert.Equal(new[] { 0, 4, 5, 10 }, EmptyGlyphRanges(font));
        CompareWithFontTools(face);
        Assert.Equal((ushort)1, face.GetGlyphIndex('i'));
        Assert.Equal((ushort)3, face.GetGlyphIndex('\u064b'));
        Assert.Equal((ushort)5, face.GetGlyphIndex('\u0653'));
        Assert.False(face.WasTableSkipped("gvar"));
    }

    [Fact]
    public void ReadsLongGlyphVariationOffsetsAgainstFontTools()
    {
        Typeface face = FontFiles.Load(ConvertToLongOffsets(FontFiles.Bytes(FontFiles.GvarEmptyRanges)));

        CompareWithFontTools(face);
    }

    [Theory]
    [InlineData("descending")]
    [InlineData("out-of-range")]
    [InlineData("truncated-record")]
    [InlineData("truncated-offset-array")]
    public void RejectsMalformedGlyphVariationRanges(string mutation)
    {
        byte[] font = FontFiles.Bytes(FontFiles.GvarEmptyRanges);
        byte[] gvar = SfntInspector.Parse(font).Bytes("gvar");

        switch (mutation)
        {
            case "descending":
                WriteU16(gvar, 20 + (3 * 2), 0);
                break;
            case "out-of-range":
                int glyphCount = SfntInspector.U16(gvar, 12);
                WriteU16(gvar, 20 + (glyphCount * 2), ushort.MaxValue);
                break;
            case "truncated-record":
                WriteU16(gvar, 20 + (2 * 2), 8);
                break;
            case "truncated-offset-array":
                gvar = gvar[..35];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        byte[] malformedFont = ReplaceTable(font, "gvar", gvar);
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(malformedFont));
    }

    [Fact]
    public void SkipsGvarWhenVariationTablesAreExcluded()
    {
        byte[] font = FontFiles.Bytes(FontFiles.GvarEmptyRanges);
        using var stream = new MemoryStream(font);
        Typeface face = new OpenFontReader().ReadWithOptions(stream, new FontReadOptions
        {
            SkipTableGroups = FontTableGroups.Variation
        })!;

        Assert.True(face.WasTableSkipped("gvar"));
        Assert.Equal((ushort)1, face.GetGlyphIndex('i'));
        Assert.Equal(11, face.GlyphCount);
    }

    [Fact]
    public void ReadAndSubsetRealFontWithEmptyGvarRanges()
    {
        Typeface face = FontFiles.Load(FontFiles.Bytes(FontFiles.GvarEmptyRanges));
        HashSet<ushort> retainedGlyphs = FontFiles.GlyphsFor(face, "i\u064b\u0653");
        SubsetResult result = FontSubsetter.Subset(face, retainedGlyphs, includeUnicodeCmap: true);
        Typeface subset = FontFiles.Load(result.FontData);

        foreach ((ushort sourceId, ushort subsetId) in result.GlyphIdMap)
        {
            Glyph sourceGlyph = face.GetGlyph(sourceId);
            Glyph subsetGlyph = subset.GetGlyph(subsetId);
            Assert.Equal(face.GetAdvanceWidthFromGlyphIndex(sourceId), subset.GetAdvanceWidthFromGlyphIndex(subsetId));
            Assert.Equal(face.GetLeftSideBearing(sourceId), subset.GetLeftSideBearing(subsetId));
            Assert.Equal(sourceGlyph.EndPoints, subsetGlyph.EndPoints);
            Assert.Equal(sourceGlyph.GlyphPoints!.Length, subsetGlyph.GlyphPoints!.Length);
            for (int i = 0; i < sourceGlyph.GlyphPoints.Length; i++)
            {
                GlyphPointF sourcePoint = sourceGlyph.GlyphPoints[i];
                GlyphPointF subsetPoint = subsetGlyph.GlyphPoints[i];
                Assert.Equal(sourcePoint.X, subsetPoint.X);
                Assert.Equal(sourcePoint.Y, subsetPoint.Y);
                Assert.Equal((bool)OnCurveField.GetValue(sourcePoint)!, (bool)OnCurveField.GetValue(subsetPoint)!);
            }
        }
    }

    private static void CompareWithFontTools(Typeface face)
    {
        using var compressed = File.OpenRead(FontFiles.PathOf(ReferencePath));
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
        using var reference = new BinaryReader(gzip);

        Assert.Equal("GVF1", System.Text.Encoding.ASCII.GetString(reference.ReadBytes(4)));
        int glyphCount = ReadU16(reference);
        Assert.Equal(glyphCount, face.GlyphCount);

        for (ushort glyphId = 0; glyphId < glyphCount; glyphId++)
        {
            ushort advance = ReadU16(reference);
            short bearing = ReadI16(reference);
            ushort endpointCount = ReadU16(reference);
            ushort pointCount = ReadU16(reference);
            var endpoints = new ushort[endpointCount];
            for (int i = 0; i < endpoints.Length; i++)
                endpoints[i] = ReadU16(reference);

            Glyph glyph = face.GetGlyph(glyphId);
            Assert.Equal(advance, face.GetAdvanceWidthFromGlyphIndex(glyphId));
            Assert.Equal(bearing, face.GetLeftSideBearing(glyphId));
            Assert.Equal(endpoints, glyph.EndPoints);
            Assert.Equal(pointCount, glyph.GlyphPoints!.Length);
            for (int pointIndex = 0; pointIndex < pointCount; pointIndex++)
            {
                short x = ReadI16(reference);
                short y = ReadI16(reference);
                bool onCurve = reference.ReadByte() != 0;
                GlyphPointF point = glyph.GlyphPoints[pointIndex];
                Assert.Equal(x, point.X);
                Assert.Equal(y, point.Y);
                Assert.Equal(onCurve, (bool)OnCurveField.GetValue(point)!);
            }
        }

        Assert.Empty(reference.ReadBytes(1));
    }

    private static byte[] ConvertToLongOffsets(byte[] font)
    {
        SfntInspector source = SfntInspector.Parse(font);
        byte[] gvar = source.Bytes("gvar");
        int glyphCount = SfntInspector.U16(gvar, 12);
        Assert.Equal((ushort)0, SfntInspector.U16(gvar, 14));

        int oldOffsetsLength = (glyphCount + 1) * 2;
        int newOffsetsLength = (glyphCount + 1) * 4;
        int addedLength = newOffsetsLength - oldOffsetsLength;
        byte[] converted = new byte[gvar.Length + addedLength];
        gvar.AsSpan(0, 20).CopyTo(converted);
        WriteU16(converted, 14, 1);
        WriteU32(converted, 8, SfntInspector.U32(gvar, 8) + (uint)addedLength);
        WriteU32(converted, 16, SfntInspector.U32(gvar, 16) + (uint)addedLength);

        for (int i = 0; i <= glyphCount; i++)
            WriteU32(converted, 20 + (i * 4), (uint)SfntInspector.U16(gvar, 20 + (i * 2)) * 2);

        gvar.AsSpan(20 + oldOffsetsLength).CopyTo(converted.AsSpan(20 + newOffsetsLength));
        return ReplaceTable(font, "gvar", converted);
    }

    private static int[] EmptyGlyphRanges(byte[] font)
    {
        byte[] gvar = SfntInspector.Parse(font).Bytes("gvar");
        int glyphCount = SfntInspector.U16(gvar, 12);
        var offsets = new ushort[glyphCount + 1];
        for (int i = 0; i < offsets.Length; i++)
            offsets[i] = SfntInspector.U16(gvar, 20 + (i * 2));
        return Enumerable.Range(0, glyphCount)
            .Where(i => offsets[i] == offsets[i + 1])
            .ToArray();
    }

    private static byte[] ReplaceTable(byte[] font, string tag, byte[] replacement)
    {
        SfntInspector source = SfntInspector.Parse(font);
        var writer = new TtfWriter(source.SfntVersion);
        foreach (SfntInspector.Table table in source.Directory)
            writer.AddTable(table.Tag, table.Tag == tag ? replacement : source.Bytes(table.Tag));
        return writer.Build();
    }

    private static ushort ReadU16(BinaryReader reader)
    {
        Span<byte> bytes = stackalloc byte[2];
        reader.ReadExactly(bytes);
        return BinaryPrimitives.ReadUInt16BigEndian(bytes);
    }

    private static short ReadI16(BinaryReader reader)
    {
        Span<byte> bytes = stackalloc byte[2];
        reader.ReadExactly(bytes);
        return BinaryPrimitives.ReadInt16BigEndian(bytes);
    }

    private static void WriteU16(byte[] bytes, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(offset), value);

    private static void WriteU32(byte[] bytes, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset), value);
}
