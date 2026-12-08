using System.Buffers.Binary;
using System.Reflection;
using OpenFontSharp.Subsetting;
using OpenFontSharp.Tests.Subsetting;

namespace OpenFontSharp.Tests;

public class SimpleGlyphDecodingTests
{
    [Fact]
    public void RepeatedFlagsAndCoordinateEncodingsSurviveSubsetting()
    {
        byte[] source = CompositeGlyphSafetyTests.Font(
            CompositeGlyphSafetyTests.SimpleGlyph(), EncodedGlyph(), CompositeGlyphSafetyTests.SimpleGlyph());
        var face = FontFiles.Load(source);
        var subset = FontSubsetter.Subset(face, new HashSet<ushort> { 1 });
        var subsetFace = FontFiles.Load(subset.FontData);

        foreach (var glyph in new[] { face.GetGlyph(1), subsetFace.GetGlyph(subset.GlyphIdMap[1]) })
        {
            Assert.Equal(new ushort[] { 4 }, glyph.EndPoints);
            Assert.Equal(new float[] { 10, 20, 15, 315, 315 }, glyph.GlyphPoints!.Select(p => p.X));
            Assert.Equal(new float[] { -4, -8, 0, -300, -300 }, glyph.GlyphPoints!.Select(p => p.Y));
            var onCurve = typeof(GlyphPointF).GetField("onCurve", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Assert.Equal(new[] { true, true, false, true, true },
                glyph.GlyphPoints!.Select(p => (bool)onCurve.GetValue(p)!));
        }
    }

    [Theory]
    [InlineData(22)]
    [InlineData(27)]
    public void TruncatedCoordinateDataAtEndOfStreamIsRejected(int length)
    {
        byte[] font = CompositeGlyphSafetyTests.Font(EncodedGlyph()[..length]);
        var parsed = SfntInspector.Parse(font);
        byte[] truncated = [.. font, .. parsed.Bytes("glyf")];
        int directoryEntry = 12 + parsed.Directory.FindIndex(table => table.Tag == "glyf") * 16;
        BinaryPrimitives.WriteUInt32BigEndian(truncated.AsSpan(directoryEntry + 8), (uint)font.Length);

        Assert.Throws<InvalidDataException>(() => FontFiles.Load(truncated));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    [InlineData(20)]
    [InlineData(21)]
    [InlineData(22)]
    [InlineData(23)]
    [InlineData(24)]
    [InlineData(25)]
    [InlineData(26)]
    [InlineData(27)]
    [InlineData(28)]
    public void TruncatedSimpleGlyphCannotConsumeFollowingRecord(int length)
    {
        byte[] font = CompositeGlyphSafetyTests.Font(EncodedGlyph()[..length], CompositeGlyphSafetyTests.SimpleGlyph());
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(font));
    }

    [Fact]
    public void TruncatedInstructionsCannotConsumeFollowingRecord()
    {
        byte[] glyph = [.. EncodedGlyph()[..12], 0, 4, 0xb1, 1];
        Assert.Throws<InvalidDataException>(() =>
            FontFiles.Load(CompositeGlyphSafetyTests.Font(glyph, CompositeGlyphSafetyTests.SimpleGlyph())));
    }

    [Fact]
    public void MultiContourGlyphCanEndExactlyAtRecordBoundary()
    {
        byte[] glyph = [0, 2, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 1, 0, 3, 0, 2, 0xb0, 0, 0x39, 3];
        var face = FontFiles.Load(CompositeGlyphSafetyTests.Font(
            CompositeGlyphSafetyTests.SimpleGlyph(), glyph, CompositeGlyphSafetyTests.SimpleGlyph()));
        var original = face.GetGlyph(1);
        Assert.Equal(new ushort[] { 1, 3 }, original.EndPoints);
        Assert.Equal(4, original.GlyphPoints!.Length);
        Assert.True(original.HasGlyphInstructions);

        var subset = FontSubsetter.Subset(face, new HashSet<ushort> { 1 });
        var restored = FontFiles.Load(subset.FontData).GetGlyph(subset.GlyphIdMap[1]);
        Assert.Equal(original.EndPoints, restored.EndPoints);
        Assert.Equal(original.GlyphPoints, restored.GlyphPoints);
        Assert.True(restored.HasGlyphInstructions);
    }

    [Fact]
    public void RealRobotoGlyphTruncatedByLocaIsRejected()
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoRegular);
        var tables = SfntInspector.Parse(source);
        uint[] locations = tables.Loca();
        int glyfOffset = tables.Get("glyf").Offset;
        int glyphId = Enumerable.Range(0, locations.Length - 2).First(i =>
            locations[i + 1] - locations[i] >= 16 &&
            SfntInspector.I16(source, glyfOffset + (int)locations[i]) > 0);
        uint shortenedEnd = locations[glyphId] + 10;
        int entry = tables.Get("loca").Offset + (glyphId + 1) * (tables.LongLoca ? 4 : 2);
        if (tables.LongLoca)
            BinaryPrimitives.WriteUInt32BigEndian(source.AsSpan(entry), shortenedEnd);
        else
            BinaryPrimitives.WriteUInt16BigEndian(source.AsSpan(entry), checked((ushort)(shortenedEnd / 2)));

        Assert.Throws<InvalidDataException>(() => FontFiles.Load(source));
    }

    [Fact]
    public void RepeatedFlagsCannotExceedPointCount()
    {
        byte[] glyph = EncodedGlyph();
        glyph[15] = 5;
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(CompositeGlyphSafetyTests.Font(glyph)));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    public void ContourEndpointsMustBeStrictlyIncreasing(ushort first, ushort second)
    {
        byte[] glyph = [0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, (byte)first, 0, (byte)second, 0, 0, 0x39, 2];
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(CompositeGlyphSafetyTests.Font(glyph)));
    }

    [Fact]
    public void LargeSimpleGlyphLoadingAvoidsTemporaryCoordinateArrays()
    {
        byte[] source = CompositeGlyphSafetyTests.Font(CompositeGlyphSafetyTests.SimpleGlyph(65535));
        FontFiles.Load(source);
        long start = GC.GetAllocatedBytesForCurrentThread();
        var face = FontFiles.Load(source);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;

        Assert.Equal(65535, face.GetGlyph(0).GlyphPoints!.Length);
        Assert.True(allocated < 1_000_000, $"Loading allocated {allocated:N0} bytes.");
    }

    private static byte[] EncodedGlyph() =>
    [
        0, 1, 0, 10, 0xfe, 0xd4, 1, 0x3b, 0, 0,
        0, 4, 0, 0,
        0x1f, 1, 0x26, 0x01, 0x31,
        10, 10, 5, 1, 44,
        4, 4, 8, 0xfe, 0xd4, 0,
    ];
}
