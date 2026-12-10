using System.Buffers.Binary;
using OpenFontSharp.Subsetting;
using OpenFontSharp.Tests.Subsetting;

namespace OpenFontSharp.Tests;

public class GdefSubsetTests
{
    private static readonly string RobotoPath = Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", "Resources", "Fonts",
        "TTF", "Roboto", "Roboto-Regular.ttf");

    [Fact]
    public void GlyphClassDefFormat1_IsRemappedInLayoutSubset()
    {
        byte[] source = ReplaceTable(ReadRobotoBytes(), "GDEF", BuildFormat1());
        var result = FontSubsetter.Subset(
            source,
            new HashSet<ushort> { 0, 2, 3, 4, 9 },
            includeUnicodeCmap: true,
            includeLayoutTables: true,
            includeColourTables: false);

        SfntInspector.Parse(result.FontData).Has("GDEF").Should().BeTrue();
        Typeface subset = ReadFont(result.FontData);

        result.GlyphIdMap[2].Should().Be(1);
        var inspector = SfntInspector.Parse(result.FontData);
        byte[] gdef = inspector.Bytes("GDEF");
        ReadU16(gdef, 4).Should().Be(12);
        ReadU16(gdef, 12).Should().Be(1);
        ReadU16(gdef, 14).Should().Be(1);
        ReadU16(gdef, 16).Should().Be(3);
        ReadU16(gdef, 18).Should().Be(1);
        ReadFont(result.FontData).Should().NotBeNull();
    }

    [Fact]
    public void GlyphClassDefFormat2_IsRemappedInLayoutSubset()
    {
        byte[] source = ReplaceTable(ReadRobotoBytes(), "GDEF", BuildFormat2());
        var result = FontSubsetter.Subset(
            source,
            new HashSet<ushort> { 0, 2, 4, 6, 9 },
            includeUnicodeCmap: true,
            includeLayoutTables: true,
            includeColourTables: false);

        Typeface subset = ReadFont(result.FontData);
        result.GlyphIdMap[2].Should().Be(1);
        result.GlyphIdMap[4].Should().Be(2);
        result.GlyphIdMap[6].Should().Be(3);
        var gdef = SfntInspector.Parse(result.FontData).Bytes("GDEF");
        ReadU16(gdef, 12).Should().Be(2);
        ReadU16(gdef, 14).Should().Be(2);
        ReadU16(gdef, 16).Should().Be(1);
        ReadU16(gdef, 18).Should().Be(1);
        ReadU16(gdef, 20).Should().Be(1);
        ReadU16(gdef, 22).Should().Be(2);
        ReadU16(gdef, 24).Should().Be(3);
        ReadU16(gdef, 26).Should().Be(3);
        subset.Should().NotBeNull();
    }

    [Fact]
    public void GlyphClassDef_IsOmittedByDefault()
    {
        byte[] source = ReplaceTable(ReadRobotoBytes(), "GDEF", BuildFormat1());

        var result = FontSubsetter.Subset(
            source,
            new HashSet<ushort> { 0, 2, 3, 4 },
            includeUnicodeCmap: true,
            includeLayoutTables: false,
            includeColourTables: false);

        SfntInspector.Parse(result.FontData).Has("GDEF").Should().BeFalse();
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void GlyphClassDefFormat2RejectsMalformedRanges(bool overlapping, bool reversed)
    {
        byte[] gdef = BuildFormat2(overlapping, reversed);

        Assert.Throws<InvalidDataException>(() => ReadFont(
            ReplaceTable(ReadRobotoBytes(), "GDEF", gdef)));
    }

    [Fact]
    public void GlyphClassDefFormat1RejectsRangeOutsideGlyphArray()
    {
        byte[] gdef = BuildFormat1(ushort.MaxValue - 1, 4);

        Assert.Throws<InvalidDataException>(() => ReadFont(
            ReplaceTable(ReadRobotoBytes(), "GDEF", gdef)));
    }

    private static byte[] ReadRobotoBytes() => File.ReadAllBytes(RobotoPath);

    private static Typeface ReadFont(byte[] bytes)
    {
        var typeface = new OpenFontReader().Read(new MemoryStream(bytes));
        Assert.NotNull(typeface);
        return typeface;
    }

    private static byte[] BuildFormat1(ushort start = 2, ushort count = 3)
    {
        using var output = new MemoryStream();
        U16(output, 1); U16(output, 0); U16(output, 12);
        U16(output, 0); U16(output, 0); U16(output, 0);
        U16(output, 1); U16(output, start); U16(output, count);
        for (ushort i = 0; i < count; i++)
            U16(output, (ushort)(i + 1));
        return output.ToArray();
    }

    private static byte[] BuildFormat2(bool overlapping = false, bool reversed = false)
    {
        using var output = new MemoryStream();
        U16(output, 1); U16(output, 0); U16(output, 12);
        U16(output, 0); U16(output, 0); U16(output, 0);
        U16(output, 2);
        U16(output, 2);
        U16(output, 2);
        U16(output, reversed ? (ushort)1 : (ushort)2);
        U16(output, 1);
        U16(output, overlapping ? (ushort)2 : (ushort)4);
        U16(output, 6);
        U16(output, 3);
        return output.ToArray();
    }

    private static byte[] ReplaceTable(byte[] font, string tag, byte[] replacement)
    {
        byte[] result = [.. font];
        int tableCount = ReadU16(result, 4);
        int record = FindTableRecord(result, tableCount, tag);
        int tableOffset = (result.Length + 3) & ~3;
        Array.Resize(ref result, tableOffset + replacement.Length);
        replacement.CopyTo(result, tableOffset);
        WriteU32(result, record + 8, (uint)tableOffset);
        WriteU32(result, record + 12, (uint)replacement.Length);

        int headRecord = FindTableRecord(result, tableCount, "head");
        int headOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(result.AsSpan(headRecord + 8));
        int headLength = (int)BinaryPrimitives.ReadUInt32BigEndian(result.AsSpan(headRecord + 12));
        result.AsSpan(headOffset + 8, 4).Clear();
        WriteU32(result, headRecord + 4, SfntInspector.Checksum(result.AsSpan(headOffset, headLength)));
        WriteU32(result, record + 4, SfntInspector.Checksum(result.AsSpan(tableOffset, replacement.Length)));
        WriteU32(result, headOffset + 8, 0xB1B0AFBAu - SfntInspector.Checksum(result));
        return result;
    }

    private static int FindTableRecord(byte[] font, int tableCount, string tag)
    {
        byte[] tagBytes = System.Text.Encoding.ASCII.GetBytes(tag);
        for (int i = 0; i < tableCount; i++)
        {
            int record = 12 + i * 16;
            if (font.AsSpan(record, 4).SequenceEqual(tagBytes))
                return record;
        }
        throw new InvalidOperationException($"The font does not contain a {tag} table.");
    }

    private static ushort ReadU16(byte[] bytes, int offset)
        => BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(offset, 2));

    private static void U16(Stream stream, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        stream.Write(bytes);
    }

    private static void WriteU32(byte[] bytes, int offset, uint value)
        => BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset, 4), value);
}
