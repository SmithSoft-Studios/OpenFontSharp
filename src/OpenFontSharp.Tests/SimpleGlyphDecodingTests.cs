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
