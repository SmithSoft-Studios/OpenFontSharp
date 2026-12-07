using System.Buffers.Binary;
using System.Reflection;
using OpenFontSharp.Subsetting;
using OpenFontSharp.Tests.Subsetting;

namespace OpenFontSharp.Tests;

public class CompositeGlyphSafetyTests
{
    [Fact]
    public void OutOfRangeComponentIsRejected()
    {
        byte[] font = Font(SimpleGlyph(), Composite(2));
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(font));
    }

    [Fact]
    public void CyclicComponentsAreRejected()
    {
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(Font(SimpleGlyph(), Composite(1))));
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(Font(SimpleGlyph(), Composite(2), Composite(1))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestingLimitAppliesToForwardAndPreviouslyResolvedReferences(bool backward)
    {
        var valid = FontFiles.Load(Chain(16, backward));
        Assert.Single(valid.GetGlyph(backward ? (ushort)16 : (ushort)1).GlyphPoints!);
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(Chain(17, backward)));
    }

    [Fact]
    public void SharedComponentsRetainTheirOutlinesAndCanBeSubset()
    {
        byte[] font = Font(SimpleGlyph(), Composite(0), Composite(0, 1), SimpleGlyph());
        var face = FontFiles.Load(font);
        Assert.Single(face.GetGlyph(1).GlyphPoints!);
        Assert.Equal(2, face.GetGlyph(2).GlyphPoints!.Length);
        var subset = FontSubsetter.Subset(face, new HashSet<ushort> { 2 });
        SubsetVerifier.VerifyFaithful(face, subset);
    }

    [Fact]
    public void TruncatedComponentDoesNotReadIntoNextGlyph()
    {
        byte[] truncated = Composite(0)[..14];
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(Font(SimpleGlyph(), truncated, SimpleGlyph())));
    }

    [Fact]
    public void CompositeSeekUsesFullOffsetBeyondFourGiB()
    {
        var assembly = typeof(OpenFontReader).Assembly;
        var locationsType = assembly.GetType("OpenFontSharp.Tables.TrueType.GlyphLocations")!;
        var locations = Activator.CreateInstance(locationsType, [2, true])!;
        var offsets = (uint[])locationsType.GetProperty("Offsets")!.GetValue(locations)!;
        offsets[0] = offsets[1] = 16;
        offsets[2] = 32;
        uint tableOffset = uint.MaxValue - 7;
        long recordOffset = (long)tableOffset + offsets[1];
        using var stream = new SparseStream(recordOffset, Composite(0));
        var readerType = assembly.GetType("OpenFontSharp.ByteOrderSwappingBinaryReader")!;
        using var reader = (BinaryReader)Activator.CreateInstance(readerType, stream)!;
        var glyfType = assembly.GetType("OpenFontSharp.Tables.TrueType.Glyf")!;
        var glyf = Activator.CreateInstance(glyfType, [locations])!;
        var headerType = assembly.GetType("OpenFontSharp.Tables.TableHeader")!;
        var header = Activator.CreateInstance(headerType, ["glyf", 0u, tableOffset, 32u])!;
        glyfType.BaseType!.GetProperty("Header", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(glyf, header);

        glyfType.GetMethod("ReadContentFrom", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(glyf, [reader]);

        Assert.Equal(recordOffset, stream.LastSeek);
    }

    [Theory]
    [InlineData(0x0003, 16)]
    [InlineData(0x000a, 16)]
    [InlineData(0x0042, 18)]
    [InlineData(0x0082, 22)]
    [InlineData(0x0102, 16)]
    [InlineData(0x0102, 18)]
    public void TruncatedArgumentsTransformsAndInstructionsAreRejected(ushort flags, int recordLength)
    {
        byte[] record = new byte[recordLength];
        BinaryPrimitives.WriteInt16BigEndian(record, -1);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(10), flags);
        if (recordLength == 18 && flags == 0x0102)
            BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(16), 1);
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(Font(SimpleGlyph(), record, SimpleGlyph())));
    }

    [Fact]
    public void ExcessiveExpandedPointsAreRejected()
    {
        Assert.Equal(65535, FontFiles.Load(Font(SimpleGlyph(65535), Composite(0))).GetGlyph(1).GlyphPoints!.Length);
        byte[] font = Font(SimpleGlyph(65535), SimpleGlyph(), Composite(0, 1));
        var error = Assert.Throws<InvalidDataException>(() => FontFiles.Load(font));
        Assert.Contains("point or contour limit", error.Message);
    }

    [Fact]
    public void ExcessiveCompositeCopyWorkIsRejected()
    {
        Assert.Equal(6181, FontFiles.Load(Font(SimpleGlyph(),
            Composite(Enumerable.Repeat((ushort)0, 6181).ToArray()))).GetGlyph(1).GlyphPoints!.Length);
        byte[] font = Font(SimpleGlyph(), Composite(Enumerable.Repeat((ushort)0, 6182).ToArray()));
        var error = Assert.Throws<InvalidDataException>(() => FontFiles.Load(font));
        Assert.Contains("work limit", error.Message);
    }

    [Fact]
    public void TotalExpandedPointLimitIsEnforced()
    {
        byte[][] glyphs = [SimpleGlyph(65535), .. Enumerable.Range(0, 65).Select(_ => Composite(0))];
        Assert.Equal(65, FontFiles.Load(Font(glyphs[..65])).GlyphCount);
        var error = Assert.Throws<InvalidDataException>(() => FontFiles.Load(Font(glyphs)));
        Assert.Contains("point or contour limit", error.Message);
    }

    [Fact]
    public void ManySimpleGlyphsDoNotConsumeCompositeExpansionBudget()
    {
        byte[][] glyphs = Enumerable.Range(0, 65).Select(_ => SimpleGlyph(65535)).ToArray();
        Assert.Equal(65, FontFiles.Load(Font(glyphs)).GlyphCount);
    }

    private static byte[] Chain(int depth, bool backward)
    {
        var glyphs = new List<byte[]> { SimpleGlyph() };
        for (int i = 1; i <= depth; i++)
            glyphs.Add(Composite((ushort)(backward ? i - 1 : i == depth ? 0 : i + 1)));
        return Font(glyphs.ToArray());
    }

    internal static byte[] SimpleGlyph(int points = 1)
    {
        using var data = new MemoryStream();
        data.Write([0, 1, 0, 0, 0, 0, 0, 0, 0, 0]);
        Span<byte> endpoint = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(endpoint, (ushort)(points - 1));
        data.Write(endpoint);
        data.Write([0, 0]);
        while (points > 0)
        {
            int run = Math.Min(points, 256);
            data.WriteByte((byte)(run > 1 ? 0x39 : 0x31));
            if (run > 1) data.WriteByte((byte)(run - 1));
            points -= run;
        }
        if (data.Length % 2 != 0) data.WriteByte(0);
        return data.ToArray();
    }

    private static byte[] Composite(params ushort[] components)
    {
        byte[] data = new byte[10 + components.Length * 6];
        BinaryPrimitives.WriteInt16BigEndian(data, -1);
        for (int i = 0; i < components.Length; i++)
        {
            int offset = 10 + i * 6;
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), (ushort)(2 | (i + 1 < components.Length ? 0x20 : 0)));
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 2), components[i]);
        }
        return data;
    }

    internal static byte[] Font(params byte[][] glyphs)
    {
        var writer = new TtfWriter();
        byte[] head = new byte[54], maxp = new byte[32], hhea = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(head, 0x10000);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(12), 0x5f0f3cf5);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18), 1000);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(50), 1);
        BinaryPrimitives.WriteUInt32BigEndian(maxp, 0x10000);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4), (ushort)glyphs.Length);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(6), ushort.MaxValue);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(8), ushort.MaxValue);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(10), ushort.MaxValue);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(12), ushort.MaxValue);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(14), 2);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(28), ushort.MaxValue);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(30), 16);
        BinaryPrimitives.WriteUInt32BigEndian(hhea, 0x10000);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), 1);
        byte[] hmtx = new byte[4 + (glyphs.Length - 1) * 2];
        BinaryPrimitives.WriteUInt16BigEndian(hmtx, 500);
        byte[] loca = new byte[(glyphs.Length + 1) * 4];
        using var glyf = new MemoryStream();
        for (int i = 0; i < glyphs.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(i * 4), (uint)glyf.Length);
            glyf.Write(glyphs[i]);
        }
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(glyphs.Length * 4), (uint)glyf.Length);
        writer.AddTable("head", head);
        writer.AddTable("maxp", maxp);
        writer.AddTable("hhea", hhea);
        writer.AddTable("hmtx", hmtx);
        writer.AddTable("OS/2", new byte[78]);
        writer.AddTable("name", [0, 0, 0, 0, 0, 6]);
        writer.AddTable("cmap",
            [0, 0, 0, 1, 0, 3, 0, 1, 0, 0, 0, 12,
             0, 4, 0, 24, 0, 0, 0, 2, 0, 2, 0, 0, 0, 0,
             0xff, 0xff, 0, 0, 0xff, 0xff, 0, 1, 0, 0]);
        writer.AddTable("loca", loca);
        writer.AddTable("glyf", glyf.ToArray());
        return writer.Build();
    }

    private sealed class SparseStream(long recordOffset, byte[] record) : Stream
    {
        private long _position;
        public long LastSeek { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => recordOffset + record.Length;
        public override long Position { get => _position; set => _position = value; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int length = (int)Math.Min(count, Math.Max(0, Length - _position));
            for (int i = 0; i < length; i++, _position++)
                buffer[offset + i] = _position >= recordOffset ? record[(int)(_position - recordOffset)] : (byte)0;
            return length;
        }
        public override long Seek(long offset, SeekOrigin origin)
        {
            _position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => Length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            LastSeek = _position;
            return _position;
        }
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
