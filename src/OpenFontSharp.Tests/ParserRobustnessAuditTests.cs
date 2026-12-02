using System.Buffers.Binary;
using System.Reflection;
using OpenFontSharp.Subsetting;
using OpenFontSharp.Tests.Subsetting;
using OpenFontSharp.TrueTypeInterperter;

namespace OpenFontSharp.Tests;

public class ParserRobustnessAuditTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Read_ZeroContourGlyphWithoutInstructions_ReturnsEmptyGlyph(bool hasLengthField)
    {
        var face = FontFiles.Load(ZeroContourFont(hasLengthField ? [0, 0] : []));
        var glyph = face.GetGlyph(0);

        glyph.GlyphPoints.Should().BeEmpty();
        glyph.EndPoints.Should().BeEmpty();
        glyph.HasGlyphInstructions.Should().Be(hasLengthField);
        face.GetGlyph(1).GlyphPoints.Should().BeEmpty();
    }

    [Fact]
    public void Read_ZeroContourGlyphWithInstructions_HintsPhantomPoints()
    {
        var face = FontFiles.Load(ZeroContourFont([0, 4, 0xb1, 1, 64, 0x38]));
        var interpreter = new TrueTypeInterpreter { Typeface = face };

        var points = interpreter.HintGlyph(0, 10);

        points.Should().HaveCount(4);
        points[1].X.Should().BeApproximately(6, 0.001f);
    }

    [Theory]
    [InlineData(new byte[] { 0, 4, 0xb1, 1 })]
    public void Read_ZeroContourGlyphWithTruncatedInstructions_Throws(byte[] data)
    {
        Action read = () => FontFiles.Load(ZeroContourFont(data));

        read.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Read_ZeroContourGlyphWithTruncatedHeader_Throws()
    {
        Action read = () => FontFiles.Load(ZeroContourFont([], 9));

        read.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Read_ZeroContourGlyphWithSinglePaddingByte_HasNoInstructions()
    {
        var face = FontFiles.Load(ZeroContourFont([0]));

        face.GetGlyph(0).HasGlyphInstructions.Should().BeFalse();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Read_InvalidGlyphLocations_Throws(int locationMutation)
    {
        Action read = () => FontFiles.Load(ZeroContourFont([], locationMutation: locationMutation));

        read.Should().Throw<InvalidDataException>();
    }

    private static byte[] ZeroContourFont(byte[] glyphData, int headerLength = 10, int locationMutation = 0)
    {
        var writer = new TtfWriter();
        byte[] head = new byte[54], maxp = new byte[32], hhea = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(0), 0x10000);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(12), 0x5f0f3cf5);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18), 1000);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(50), 1);
        BinaryPrimitives.WriteUInt32BigEndian(maxp.AsSpan(0), 0x10000);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(14), 2);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(24), 16);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), 1);
        byte[] hmtx = [1, 0xf4, 0, 0, 0, 0];
        byte[] glyf = [.. new byte[headerLength], .. glyphData, .. new byte[10]];
        byte[] loca = new byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(4), (uint)(headerLength + glyphData.Length));
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(8), (uint)glyf.Length);
        if (locationMutation == 1)
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(8), (uint)glyf.Length + 1);
        else if (locationMutation == 2)
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(8), 0);
        writer.AddTable("head", head);
        writer.AddTable("maxp", maxp);
        writer.AddTable("hhea", hhea);
        writer.AddTable("hmtx", hmtx);
        writer.AddTable("OS/2", new byte[78]);
        writer.AddTable("name", [0, 0, 0, 0, 0, 6]);
        writer.AddTable("cmap", new byte[4]);
        writer.AddTable("cvt ", [0, 0]);
        writer.AddTable("prep", [1]);
        writer.AddTable("loca", loca);
        writer.AddTable("glyf", glyf);
        return writer.Build();
    }

    [Fact]
    public void Format12CmapRejectsReservedFieldsAndOversizedGroupCounts()
    {
        byte[] original = FontFiles.Bytes(FontFiles.RobotoRegular);
        byte[] source = FontSubsetter.Subset(
            original, new HashSet<ushort> { 0, 1, 2, 3 }, includeUnicodeCmap: true).FontData;
        int subtable = FindCmapFormat12(source);

        byte[] reserved = (byte[])source.Clone();
        BinaryPrimitives.WriteUInt16BigEndian(reserved.AsSpan(subtable + 2), 1);
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(reserved));

        byte[] oversized = (byte[])source.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(oversized.AsSpan(subtable + 12), 100_000);
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(oversized));
    }

    [Fact]
    public void MissingRequiredTableAndTruncatedPreviewThrowInvalidDataException()
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoRegular);
        int tableCount = BinaryPrimitives.ReadUInt16BigEndian(source.AsSpan(4));
        for (int i = 0; i < tableCount; i++)
        {
            int record = 12 + i * 16;
            if (source.AsSpan(record, 4).SequenceEqual("head"u8))
            {
                source[record] = (byte)'x';
                break;
            }
        }

        Assert.Throws<InvalidDataException>(() => FontFiles.Load(source));
        Assert.Throws<InvalidDataException>(() => new OpenFontReader().ReadPreview(new MemoryStream([0])));
    }

    [Fact]
    public void FontCollectionCountIsCappedBeforeAllocation()
    {
        byte[] collection = FontFiles.Bytes(FontFiles.RobotoCollection);
        BinaryPrimitives.WriteUInt32BigEndian(collection.AsSpan(8), uint.MaxValue);

        Assert.Throws<InvalidDataException>(() =>
            new OpenFontReader().ReadPreview(new MemoryStream(collection)));
    }

    [Fact]
    public void TruncatedSvgDocumentThrowsInvalidDataException()
    {
        ReadSvgTable(CreateSvgTable(1))
            .Should().BeOfType<TargetInvocationException>()
            .Which.InnerException.Should().BeOfType<InvalidDataException>();
    }

    [Fact]
    public void OversizedSvgDocumentIsRejectedBeforeAllocation()
    {
        ReadSvgTable(CreateSvgTable(64 * 1024 * 1024 + 1))
            .Should().BeOfType<TargetInvocationException>()
            .Which.InnerException.Should().BeOfType<InvalidDataException>();
    }

    private static Exception? ReadSvgTable(byte[] table)
    {
        var type = typeof(Typeface).Assembly.GetType("OpenFontSharp.Tables.BitmapAndSvgFonts.SvgTable")!;
        var instance = Activator.CreateInstance(type, nonPublic: true)!;
        var read = type.GetMethod("ReadContentFrom", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var headerType = typeof(Typeface).Assembly.GetType("OpenFontSharp.Tables.TableHeader")!;
        var header = Activator.CreateInstance(headerType, ["SVG ", 0u, 0u, (uint)table.Length])!;
        type.BaseType!.GetProperty("Header", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(instance, header);
        using var stream = new MemoryStream(table);
        var readerType = typeof(Typeface).Assembly.GetType("OpenFontSharp.ByteOrderSwappingBinaryReader")!;
        using var reader = (BinaryReader)Activator.CreateInstance(readerType, stream)!;

        return Record.Exception(() => read.Invoke(instance, [reader]));
    }

    private static byte[] CreateSvgTable(uint documentLength)
    {
        byte[] table = new byte[24];
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(2), 10);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(10), 1);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(16), 14);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(20), documentLength);
        return table;
    }

    [Fact]
    public void RealFontTruncationsAndTableByteFlipsFailCleanly()
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoRegular);
        int tableCount = BinaryPrimitives.ReadUInt16BigEndian(source.AsSpan(4));
        int cases = 0;

        for (int i = 0; i < 64; i++)
        {
            int length = source.Length * i / 64;
            AssertCleanFailure(source.AsSpan(0, length).ToArray(), $"truncation at {length}");
            cases++;
        }

        for (int i = 0; i < tableCount; i++)
        {
            int record = 12 + i * 16;
            int offset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(source.AsSpan(record + 8)));
            uint length = BinaryPrimitives.ReadUInt32BigEndian(source.AsSpan(record + 12));
            if (length == 0)
                continue;

            byte[] corrupted = (byte[])source.Clone();
            corrupted[offset] ^= 0x80;
            AssertCleanFailure(corrupted, $"byte flip in table {i}");
            cases++;
        }

        cases.Should().Be(64 + tableCount);
    }

    private static void AssertCleanFailure(byte[] data, string scenario)
    {
        try
        {
            _ = FontFiles.Load(data);
        }
        catch (Exception exception)
        {
            (exception is OpenFontNotSupportedException or NotSupportedException or InvalidDataException)
                .Should().BeTrue($"{scenario} threw {exception.GetType().Name}");
        }
    }

    private static int FindCmapFormat12(byte[] font)
    {
        int tableCount = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        int cmapOffset = -1;
        for (int i = 0; i < tableCount; i++)
        {
            int record = 12 + i * 16;
            if (font.AsSpan(record, 4).SequenceEqual("cmap"u8))
            {
                cmapOffset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8)));
                break;
            }
        }

        cmapOffset.Should().BeGreaterThanOrEqualTo(0);
        int encodingCount = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(cmapOffset + 2));
        for (int i = 0; i < encodingCount; i++)
        {
            int record = cmapOffset + 4 + i * 8;
            int offset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 4)));
            int subtable = cmapOffset + offset;
            if (BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(subtable)) == 12)
                return subtable;
        }

        throw new InvalidDataException("The Roboto fixture has no format 12 cmap.");
    }
}
