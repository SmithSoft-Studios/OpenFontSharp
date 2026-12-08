using System.Reflection;
using OpenFontSharp.Subsetting;
using OpenFontSharp.Tests.Subsetting;

namespace OpenFontSharp.Tests;

public class SourceCaptureTests
{
    private static readonly Func<Stream, int, byte[]?> Capture = typeof(OpenFontReader)
        .GetMethod("CaptureOriginalBytes", BindingFlags.NonPublic | BindingFlags.Static)!
        .CreateDelegate<Func<Stream, int, byte[]?>>();
    private static readonly Func<Stream, int, byte[]> CaptureKnownLengthBytes = typeof(OpenFontReader)
        .GetMethod("CaptureKnownLengthBytes", BindingFlags.NonPublic | BindingFlags.Static)!
        .CreateDelegate<Func<Stream, int, byte[]>>();

    [Fact]
    public void MemoryStreamCaptureCopiesVisibleBytesAndRestoresPosition()
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        byte[] storage = new byte[font.Length + 20];
        font.CopyTo(storage, 10);
        using var stream = new MemoryStream(storage, 10, font.Length);
        stream.Position = 37;

        byte[] captured = Assert.IsType<byte[]>(Capture(stream, 0));

        Assert.Equal(font, captured);
        Assert.Equal(37, stream.Position);
        storage[10] ^= 0xff;
        Assert.Equal(font, captured);
    }

    [Fact]
    public void FileStreamCaptureCopiesBytesAndRestoresPosition()
    {
        using var stream = File.OpenRead(FontFiles.PathOf(FontFiles.RobotoRegular));
        stream.Position = 17;

        Assert.Equal(FontFiles.Bytes(FontFiles.RobotoRegular), Capture(stream, 0));
        Assert.Equal(17, stream.Position);
    }

    [Fact]
    public void MemoryStreamCaptureAvoidsAnExtraSourceSizedAllocation()
    {
        byte[] bytes = new byte[4 * 1024 * 1024];
        using var stream = new MemoryStream(bytes);
        Capture(stream, 0);
        long start = GC.GetAllocatedBytesForCurrentThread();
        byte[] result = Assert.IsType<byte[]>(Capture(stream, 0));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;

        Assert.Equal(bytes.Length, result.Length);
        Assert.True(allocated < bytes.Length + 256 * 1024, $"Allocated {allocated} bytes");
    }

    [Fact]
    public void ReadOptionsCanSkipRetainingOriginalSourceBytes()
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoRegular);
        var stream = new MemoryStream(source);

        var face = Assert.IsType<Typeface>(new OpenFontReader().ReadWithOptions(
            stream, new FontReadOptions { RetainOriginalFontData = false }));

        Assert.False(stream.CanRead);
        Assert.NotEqual((ushort)0, face.GetGlyphIndex('A'));
        Assert.Null(face.GetOriginalFontData());
        Assert.Throws<NotSupportedException>(() =>
            FontSubsetter.Subset(face, new HashSet<ushort> { face.GetGlyphIndex('A') }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Woff2ReadOptionsCanSkipRetainingOriginalSource(bool fileStream)
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoWoff2);
        Stream stream = fileStream
            ? File.OpenRead(FontFiles.PathOf(FontFiles.RobotoWoff2))
            : new MemoryStream(source);

        var face = Assert.IsType<Typeface>(new OpenFontReader().ReadWithOptions(
            stream, new FontReadOptions { RetainOriginalFontData = false }));

        Assert.False(stream.CanRead);
        Assert.NotEqual((ushort)0, face.GetGlyphIndex('A'));
        Assert.Null(face.GetOriginalFontData());
        Assert.Throws<NotSupportedException>(() =>
            FontSubsetter.Subset(face, new HashSet<ushort> { face.GetGlyphIndex('A') }));
    }

    [Fact]
    public void CollectionMemberReadCanSkipRetainingOriginalSourceBytes()
    {
        byte[] collection = FontFiles.Bytes(FontFiles.RobotoCollection);
        int memberOffset = (int)SfntInspector.U32(collection, 16);
        var stream = new MemoryStream(collection);

        var face = Assert.IsType<Typeface>(new OpenFontReader().ReadWithOptions(
            stream, new FontReadOptions { RetainOriginalFontData = false }, memberOffset));

        Assert.False(stream.CanRead);
        Assert.NotEqual((ushort)0, face.GetGlyphIndex('A'));
        Assert.Null(face.GetOriginalFontData());
    }

    [Fact]
    public void FileStreamCaptureAvoidsAnExtraSourceSizedAllocation()
    {
        using var stream = File.OpenRead(FontFiles.PathOf(FontFiles.RobotoRegular));
        Capture(stream, 0);
        long start = GC.GetAllocatedBytesForCurrentThread();
        byte[] result = Assert.IsType<byte[]>(Capture(stream, 0));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;

        Assert.True(allocated < result.Length + 32 * 1024, $"Allocated {allocated} bytes");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void KnownLengthCaptureHandlesLengthChangesAndShortReads(int lengthDelta)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        using var stream = new CustomStream(font);

        Assert.Equal(font, CaptureKnownLengthBytes(stream, font.Length + lengthDelta));
    }

    [Fact]
    public void SeekableWrapperCaptureUsesSingleSourceSizedAllocation()
    {
        byte[] bytes = new byte[4 * 1024 * 1024];
        using var stream = new BufferedStream(new MemoryStream(bytes));
        stream.Position = 37;
        Capture(stream, 0);

        long start = GC.GetAllocatedBytesForCurrentThread();
        byte[] result = Assert.IsType<byte[]>(Capture(stream, 0));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;

        Assert.Equal(bytes, result);
        Assert.Equal(37, stream.Position);
        Assert.True(allocated < bytes.Length + 256 * 1024, $"Allocated {allocated} bytes");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void SeekableWrapperCaptureRetriesWhenReportedLengthChanges(int lengthDelta)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        using var stream = new CustomStream(font) { LengthDelta = lengthDelta };

        Assert.Equal(font, Capture(stream, 0));
    }

    [Fact]
    public void BufferedCollectionMemberCaptureRetainsStandaloneSubsetSource()
    {
        byte[] collection = FontFiles.Bytes(FontFiles.RobotoCollection);
        int boldOffset = (int)SfntInspector.U32(collection, 16);
        Typeface expectedFace = FontFiles.Load(collection, boldOffset);
        HashSet<ushort> glyphs = FontFiles.GlyphsFor(expectedFace, "Hello");
        byte[] expectedSubset = FontSubsetter.Subset(expectedFace, glyphs).FontData;

        var stream = new BufferedStream(new MemoryStream(collection));
        Typeface actualFace = new OpenFontReader().Read(stream, boldOffset)!;

        Assert.False(stream.CanRead);
        Assert.Equal(expectedSubset, FontSubsetter.Subset(actualFace, glyphs).FontData);
    }

    [Fact]
    public void CustomStreamShortReadsAndCaptureFailuresPreserveExistingBehavior()
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        using var stream = new CustomStream(font);
        stream.Position = 19;
        Assert.Equal(font, Capture(stream, 0));
        Assert.Equal(19, stream.Position);

        stream.FailLength = true;
        Assert.Null(Capture(stream, 0));
        Assert.Equal(19, stream.Position);
        stream.FailLength = false;
        stream.FailNextRead = true;
        Assert.Null(Capture(stream, 0));
        Assert.Equal(19, stream.Position);
        stream.Position = 0;
        var face = new OpenFontReader().Read(stream);
        Assert.NotNull(face);
        Assert.Equal(font, face.GetOriginalFontData());
    }

    [Fact]
    public void CaptureFailureDoesNotPreventParsingAndReaderClosesStream()
    {
        var stream = new CustomStream(FontFiles.Bytes(FontFiles.RobotoRegular)) { FailNextRead = true };

        var face = new OpenFontReader().Read(stream);

        Assert.NotNull(face);
        Assert.Null(face.GetOriginalFontData());
        Assert.Throws<NotSupportedException>(() => FontSubsetter.Subset(face, new HashSet<ushort> { 1 }));
        Assert.False(stream.CanRead);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Woff2RetainsDetachedSourceAndSupportsSubsetting(bool fileStream)
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoWoff2);
        Stream stream = fileStream
            ? File.OpenRead(FontFiles.PathOf(FontFiles.RobotoWoff2))
            : new MemoryStream(source);
        var face = Assert.IsType<Typeface>(new OpenFontReader().Read(stream));

        Assert.False(stream.CanRead);
        Assert.Equal(source, face.GetOriginalFontData());
        var glyphs = FontFiles.GlyphsFor(face, "Hello");
        byte[] expected = FontSubsetter.Subset(source, glyphs).FontData;
        source[0] ^= 0xff;
        Assert.Equal(expected, FontSubsetter.Subset(face, glyphs).FontData);
    }

    [Fact]
    public void Woff2CaptureFailureStillDecodesAndClosesStream()
    {
        var stream = new CustomStream(FontFiles.Bytes(FontFiles.RobotoWoff2)) { FailNextRead = true };
        var face = Assert.IsType<Typeface>(new OpenFontReader().Read(stream));

        Assert.False(stream.CanRead);
        Assert.Null(face.GetOriginalFontData());
        Assert.NotEqual((ushort)0, face.GetGlyphIndex('A'));
        Assert.Throws<NotSupportedException>(() => FontSubsetter.Subset(face, new HashSet<ushort> { 1 }));
    }

    [Fact]
    public void Woff2CapturedSourceRejectsTruncation()
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoWoff2);
        Assert.Throws<InvalidDataException>(() => new OpenFontReader().Read(new MemoryStream(source[..47])));
    }

    [Fact]
    public void Woff2WithoutSourceRetentionStillRejectsTruncation()
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoWoff2);
        Assert.Throws<InvalidDataException>(() => new OpenFontReader().ReadWithOptions(
            new MemoryStream(source[..47]), new FontReadOptions { RetainOriginalFontData = false }));
    }

    [Fact]
    public void Woff2CapturedSourceWorksWithReadOptions()
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoWoff2);
        var face = Assert.IsType<Typeface>(new OpenFontReader().ReadWithOptions(
            new MemoryStream(source), new FontReadOptions { SkipTableGroups = FontTableGroups.AdvancedLayout }));

        Assert.True(face.WasTableSkipped("GPOS"));
        Assert.Equal(source, face.GetOriginalFontData());
        var glyphs = FontFiles.GlyphsFor(face, "Hello");
        Assert.Equal(FontSubsetter.Subset(source, glyphs).FontData,
            FontSubsetter.Subset(face, glyphs).FontData);
    }

    [Fact]
    public void Woff2MemoryStreamReusesCapturedSourceForDecoding()
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoWoff2);
        static Typeface Load(Stream stream) => new OpenFontReader().Read(stream)!;
        Load(new MemoryStream(source));
        Load(new BufferedStream(new MemoryStream(source)));

        long start = GC.GetAllocatedBytesForCurrentThread();
        var direct = Load(new MemoryStream(source));
        long directBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        start = GC.GetAllocatedBytesForCurrentThread();
        var buffered = Load(new BufferedStream(new MemoryStream(source)));
        long bufferedBytes = GC.GetAllocatedBytesForCurrentThread() - start;

        Assert.NotNull(direct);
        Assert.NotNull(buffered);
        Assert.Equal(direct.GlyphCount, buffered.GlyphCount);
        Assert.True(bufferedBytes - directBytes > source.Length * 3 / 2,
            $"Direct: {directBytes}, buffered: {bufferedBytes}");
    }

    private sealed class CustomStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream _inner = new(bytes);
        public bool FailNextRead { get; set; }
        public bool FailLength { get; set; }
        public int LengthDelta { get; set; }
        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => FailLength ? throw new NotSupportedException() : _inner.Length + LengthDelta;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (FailNextRead)
            {
                FailNextRead = false;
                throw new IOException("Simulated capture failure.");
            }
            return _inner.Read(buffer, offset, Math.Min(count, 97));
        }
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void Flush() => _inner.Flush();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
