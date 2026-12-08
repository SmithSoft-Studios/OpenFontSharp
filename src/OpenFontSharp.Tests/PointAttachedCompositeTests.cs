using System.Buffers.Binary;
using System.Reflection;
using OpenFontSharp.Subsetting;
using OpenFontSharp.Tests.Subsetting;

namespace OpenFontSharp.Tests;

public class PointAttachedCompositeTests
{
    private static readonly FontReadOptions Options = new() { AlignCompositePoints = true };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AlignsScaledChildPointWithoutChangingLegacyMode(bool words)
    {
        byte[] font = CompositeGlyphSafetyTests.Font(PointGlyph(), Composite(words, 0, 0));
        var legacy = FontFiles.Load(font);
        var aligned = Read(font);

        Assert.Equal(10, legacy.GetGlyph(1).GlyphPoints![1].X);
        var points = aligned.GetGlyph(1).GlyphPoints!;
        Assert.Equal(20, points[0].X);
        Assert.Equal(40, points[0].Y);
        Assert.Equal(20, points[1].X);
        Assert.Equal(40, points[1].Y);
        Assert.Equal(new ushort[] { 0, 1 }, aligned.GetGlyph(1).EndPoints);
    }

    [Fact]
    public void SupportsFractionalTransformedAttachmentAndRestoration()
    {
        byte[] font = CompositeGlyphSafetyTests.Font(TwoPointGlyph(), Composite(false, 0, 0, 0x2000));
        var face = Read(font);
        var point = face.GetGlyph(1).GlyphPoints![3];
        Assert.Equal(22, point.X);
        Assert.Equal(42.5, point.Y);
        var ticket = face.TrimDown();
        Assert.NotNull(ticket);
        face.RestoreUp(ticket, new MemoryStream(font));
        Assert.Equal(point.X, face.GetGlyph(1).GlyphPoints![3].X);
        Assert.Equal(point.Y, face.GetGlyph(1).GlyphPoints![3].Y);
    }

    [Fact]
    public void WordPointNumbersAreUnsignedAndCanExceed255()
    {
        byte[] font = CompositeGlyphSafetyTests.Font(
            CompositeGlyphSafetyTests.SimpleGlyph(257), Composite(true, 256, 256));
        Assert.Equal(514, Read(font).GetGlyph(1).GlyphPoints!.Length);
    }

    [Fact]
    public void MatrixTransformPrecedesAlignmentToLaterParentPoint()
    {
        byte[] record = new byte[30];
        BinaryPrimitives.WriteInt16BigEndian(record, -1);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(10), 0x22);
        record[14] = 10;
        record[15] = 20;
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(16), 0x80);
        record[20] = 1;
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(24), 0x4000);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(26), 0x4000);
        var points = Read(CompositeGlyphSafetyTests.Font(TwoPointGlyph(), record)).GetGlyph(1).GlyphPoints!;
        Assert.Equal(23, points[2].X);
        Assert.Equal(44, points[2].Y);
        Assert.Equal(26, points[3].X);
        Assert.Equal(46, points[3].Y);
    }

    [Theory]
    [InlineData(0x0040, 0x2000, 0, 0, 0xc000, 1, -3)]
    [InlineData(0x0008, 0xc000, 0, 0, 0, -2, -3)]
    [InlineData(0x0080, 0, 0x4000, 0xc000, 0, -3, 2)]
    [InlineData(0x0080, 0x2000, 0x1000, 0xc000, 0x4000, -2, 3.5)]
    public void AlignsAfterDifferentTransforms(ushort flags, ushort m00, ushort m01,
        ushort m10, ushort m11, double dx, double dy)
    {
        int matrixLength = flags == 8 ? 2 : flags == 0x40 ? 4 : 8;
        byte[] record = new byte[22 + matrixLength];
        BinaryPrimitives.WriteInt16BigEndian(record, -1);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(10), 0x22);
        record[14] = 10;
        record[15] = 20;
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(16), flags);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(22), m00);
        if (flags == 0x40)
            BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(24), m11);
        else if (flags == 0x80)
        {
            BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(24), m01);
            BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(26), m10);
            BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(28), m11);
        }
        var points = Read(CompositeGlyphSafetyTests.Font(TwoPointGlyph(), record)).GetGlyph(1).GlyphPoints!;
        Assert.Equal(points[0].X, points[2].X);
        Assert.Equal(points[0].Y, points[2].Y);
        Assert.Equal(dx, points[3].X - points[2].X);
        Assert.Equal(dy, points[3].Y - points[2].Y);
    }

    [Fact]
    public void MixedComponentsUseAccumulatedIndicesWithoutMutatingSharedOutline()
    {
        byte[] record = new byte[28];
        BinaryPrimitives.WriteInt16BigEndian(record, -1);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(10), 0x22);
        record[14] = 10;
        record[15] = 20;
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(16), 0x22);
        record[20] = unchecked((byte)-5);
        record[26] = 3;
        record[27] = 1;
        var face = Read(CompositeGlyphSafetyTests.Font(TwoPointGlyph(), record));
        var source = face.GetGlyph(0);
        var result = face.GetGlyph(1);
        Assert.Equal(new ushort[] { 1, 3, 5 }, result.EndPoints);
        Assert.Equal(8, result.GlyphPoints![3].X);
        Assert.Equal(24, result.GlyphPoints[3].Y);
        Assert.Equal(result.GlyphPoints[3].X, result.GlyphPoints[5].X);
        Assert.Equal(result.GlyphPoints[3].Y, result.GlyphPoints[5].Y);
        Assert.Equal(11, source.GlyphPoints![0].X);
        Assert.Equal(21, source.GlyphPoints[0].Y);
        Assert.Equal(13, source.GlyphPoints[1].X);
        Assert.Equal(24, source.GlyphPoints[1].Y);
    }

    [Fact]
    public void EmptyChildPhantomDoesNotChangeTheVisibleOutline()
    {
        byte[] composite = Composite(false, 0, 0);
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(18), 1);
        byte[] font = CompositeGlyphSafetyTests.Font(PointGlyph(), [], composite);
        Glyph result = Read(font).GetGlyph(2);
        Assert.Single(result.GlyphPoints!);
        Assert.Equal(new ushort[] { 0 }, result.EndPoints);
        Assert.Equal(20, result.Bounds.XMin);
        Assert.Equal(40, result.Bounds.YMin);
    }

    [Fact]
    public void NestedCompositeCanAttachToPreviouslyExpandedPoint()
    {
        byte[] outer = Composite(false, 1, 0);
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(12), 1);
        var points = Read(CompositeGlyphSafetyTests.Font(PointGlyph(), Composite(false, 0, 0), outer))
            .GetGlyph(2).GlyphPoints!;
        Assert.Equal(3, points.Length);
        Assert.Equal(points[1].X, points[2].X);
        Assert.Equal(points[1].Y, points[2].Y);
    }

    [Fact]
    public void ForwardNestedCompositeResolvesBeforeAttachment()
    {
        byte[] outer = Composite(false, 1, 0);
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(12), 2);
        var face = Read(CompositeGlyphSafetyTests.Font(PointGlyph(), outer, Composite(false, 0, 0)));
        var points = face.GetGlyph(1).GlyphPoints!;
        Assert.Equal(3, points.Length);
        Assert.Equal(points[1].X, points[2].X);
        Assert.Equal(points[1].Y, points[2].Y);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0x0004)]
    [InlineData(0x0800)]
    [InlineData(0x1000)]
    public void XyOffsetBehaviorRemainsUnchangedInBothModes(ushort offsetFlag)
    {
        byte[] record = new byte[24];
        BinaryPrimitives.WriteInt16BigEndian(record, -1);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(10), (ushort)(0x2a | offsetFlag));
        record[14] = 10;
        record[15] = 20;
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(16), 0x2000);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(18), 2);
        byte[] font = CompositeGlyphSafetyTests.Font(TwoPointGlyph(), record);
        var legacy = FontFiles.Load(font).GetGlyph(1).GlyphPoints!;
        var aligned = Read(font).GetGlyph(1).GlyphPoints!;
        Assert.Equal(15.5, aligned[0].X);
        Assert.Equal(30.5, aligned[0].Y);
        Assert.Equal(16.5, aligned[1].X);
        Assert.Equal(32, aligned[1].Y);
        Assert.Equal(legacy.Select(p => (p.X, p.Y)), aligned.Select(p => (p.X, p.Y)));
    }

    [Fact]
    public void SafetyChecksAlsoApplyWhenAlignmentIsEnabled()
    {
        byte[] invalid = Composite(false, 0, 0);
        BinaryPrimitives.WriteUInt16BigEndian(invalid.AsSpan(12), 2);
        Assert.Throws<InvalidDataException>(() => Read(CompositeGlyphSafetyTests.Font(PointGlyph(), invalid)));
        byte[] cycle = Composite(false, 0, 0);
        BinaryPrimitives.WriteUInt16BigEndian(cycle.AsSpan(12), 1);
        Assert.Throws<InvalidDataException>(() => Read(CompositeGlyphSafetyTests.Font(PointGlyph(), cycle)));
        Assert.Throws<InvalidDataException>(() => Read(CompositeGlyphSafetyTests.Font(PointGlyph(), cycle[..14])));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsCompositeInstructionsFlaggedOnAnEarlierComponent(bool align)
    {
        byte[] record = CompositeWithEarlyInstructions();
        byte[] font = CompositeGlyphSafetyTests.Font(PointGlyph(), record, PointGlyph(4, 5));
        Typeface face = align ? Read(font) : FontFiles.Load(font);
        var property = typeof(Glyph).GetProperty("GlyphInstructions", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Equal(new byte[] { 0xb0, 1, 0x21 }, (byte[])property.GetValue(face.GetGlyph(1))!);
        var subset = FontSubsetter.Subset(face, new HashSet<ushort> { 1 });
        Typeface subsetFace = align ? Read(subset.FontData) : FontFiles.Load(subset.FontData);
        ushort id = subset.GlyphIdMap[1];
        Assert.Equal(new byte[] { 0xb0, 1, 0x21 }, (byte[])property.GetValue(subsetFace.GetGlyph(id))!);
        var ticket = subsetFace.TrimDown();
        Assert.NotNull(ticket);
        subsetFace.RestoreUp(ticket, new MemoryStream(subset.FontData));
        Assert.Equal(new byte[] { 0xb0, 1, 0x21 }, (byte[])property.GetValue(subsetFace.GetGlyph(id))!);
    }

    [Theory]
    [InlineData(false, 22)]
    [InlineData(true, 22)]
    [InlineData(false, 24)]
    [InlineData(true, 24)]
    public void RejectsTruncatedInstructionsFlaggedOnAnEarlierComponent(bool align, int length)
    {
        byte[] record = CompositeWithEarlyInstructions()[..length];
        byte[] font = CompositeGlyphSafetyTests.Font(PointGlyph(), record, PointGlyph());
        Assert.Throws<InvalidDataException>(() => align ? Read(font) : FontFiles.Load(font));
    }

    [Fact]
    public void NestedOffCurveAttachmentsSurviveSubsettingAndRestoration()
    {
        byte[] font = NestedFixture();
        var face = Read(font);
        AssertNestedReference(face, 4);
        var subset = FontSubsetter.Subset(face, new HashSet<ushort> { 4 });
        var originalTables = SfntInspector.Parse(font);
        var subsetTables = SfntInspector.Parse(subset.FontData);
        foreach ((ushort id, int[] offsets) in new[]
        {
            ((ushort)2, new[] { 12, 18 }),
            ((ushort)3, new[] { 12, 26 }),
            ((ushort)4, new[] { 12, 18 })
        })
        {
            byte[] expected = originalTables.GlyphRecord(id);
            foreach (int offset in offsets)
            {
                ushort child = SfntInspector.U16(expected, offset);
                BinaryPrimitives.WriteUInt16BigEndian(expected.AsSpan(offset), subset.GlyphIdMap[child]);
            }
            Assert.Equal(expected, subsetTables.GlyphRecord(subset.GlyphIdMap[id]));
        }
        var subsetFace = Read(subset.FontData);
        ushort subsetId = subset.GlyphIdMap[4];
        AssertNestedReference(subsetFace, subsetId);
        Assert.Equal(face.GetAdvanceWidthFromGlyphIndex(4), subsetFace.GetAdvanceWidthFromGlyphIndex(subsetId));
        Assert.Equal(face.GetLeftSideBearing(4), subsetFace.GetLeftSideBearing(subsetId));
        var ticket = subsetFace.TrimDown();
        Assert.NotNull(ticket);
        subsetFace.RestoreUp(ticket, new MemoryStream(subset.FontData));
        AssertNestedReference(subsetFace, subsetId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UseMyMetricsDoesNotOverrideLayoutMetrics(bool align)
    {
        byte[] composite = CompositeWithEarlyInstructions();
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(10), 0x322);
        var source = SfntInspector.Parse(CompositeGlyphSafetyTests.Font(PointGlyph(), composite));
        byte[] hhea = source.Bytes("hhea");
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), 2);
        byte[] hmtx = [0x01, 0x90, 0xff, 0xf6, 0x01, 0xf4, 0, 22];
        var writer = new TtfWriter();
        foreach (var table in source.Directory)
            writer.AddTable(table.Tag, table.Tag == "hhea" ? hhea : table.Tag == "hmtx" ? hmtx : source.Bytes(table.Tag));
        byte[] font = writer.Build();
        Typeface face = align ? Read(font) : FontFiles.Load(font);
        Assert.Equal((ushort)400, face.GetAdvanceWidthFromGlyphIndex(0));
        Assert.Equal((ushort)500, face.GetAdvanceWidthFromGlyphIndex(1));
        Assert.Equal((short)22, face.GetLeftSideBearing(1));
    }

    [Theory]
    [InlineData(0, 6)]
    [InlineData(6, 0)]
    public void RejectsOutOfRangeAttachmentPoints(int parent, int child)
    {
        byte[] font = CompositeGlyphSafetyTests.Font(PointGlyph(), Composite(false, parent, child));
        Assert.Throws<InvalidDataException>(() => Read(font));
    }

    [Fact]
    public void RejectsParentPointInAComponentNotYetAssembled()
    {
        byte[] font = CompositeGlyphSafetyTests.Font(PointGlyph(), Composite(false, 1, 0));
        Assert.Throws<InvalidDataException>(() => Read(font));
    }

    [Theory]
    [InlineData(0, 20d, 0d)]
    [InlineData(1, 520d, 0d)]
    [InlineData(2, 0d, 45d)]
    [InlineData(3, 0d, -555d)]
    public void AlignsChildOutlineToEachParentPhantom(int phantomIndex, double expectedX, double expectedY)
    {
        byte[] composite = Composite(false, 2 + phantomIndex, 0, 0x4000);
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(18), 1);
        switch (phantomIndex)
        {
            case 0:
                SetBounds(composite, 20, 0, 20, 40);
                break;
            case 1:
                SetBounds(composite, 20, 0, 520, 40);
                break;
            case 2:
                SetBounds(composite, 0, 40, 20, 45);
                break;
            default:
                SetBounds(composite, 0, -555, 20, 45);
                break;
        }
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(
            PointGlyph(10, 20), PointGlyph(30, 40), composite));
        GlyphPointF[] points = Read(font).GetGlyph(2).GlyphPoints!;

        Assert.Equal(2, points.Length);
        Assert.Equal(20, points[0].X);
        Assert.Equal(40, points[0].Y);
        Assert.Equal(expectedX, points[1].X);
        Assert.Equal(expectedY, points[1].Y);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AlignsRepeatedNestedChildPhantomToParentPhantom(int phantomIndex)
    {
        byte[] inner = Composite(false, 0, 0, 0x4000);
        SetBounds(inner, 20, 40, 20, 40);
        byte[] outer = Composite(false, 4 + phantomIndex, 2 + phantomIndex, 0x4000);
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(10), 0x222);
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(18), 1);
        SetBounds(outer, 20, 40, 30, 60);
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(
            PointGlyph(10, 20), inner, outer));
        font = WithHorizontalAdvances(font, 100, 333, 700);
        GlyphPointF[] points = Read(font, new FontReadOptions
        {
            AlignCompositePoints = true,
            UseHalfAdvanceWidthForVerticalPhantomX = true
        }).GetGlyph(2).GlyphPoints!;

        Assert.Equal(new float[] { 30, 30, 20, 20 }, points.Select(point => point.X));
        Assert.Equal(new float[] { 60, 60, 40, 40 }, points.Select(point => point.Y));
    }

    [Fact]
    public void ParentPhantomIndicesUseTheFinalCompositePointCount()
    {
        byte[] inner = Composite(false, 0, 0, 0x4000);
        SetBounds(inner, 20, 40, 20, 40);
        byte[] outer = new byte[28];
        BinaryPrimitives.WriteInt16BigEndian(outer, -1);
        SetBounds(outer, 20, 40, 30, 60);
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(10), 0x222);
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(12), 1);
        outer[14] = 10;
        outer[15] = 20;
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(16), 0x20);
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(18), 1);
        outer[20] = 6;
        outer[21] = 3;
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(22), 0x02);
        outer[26] = 10;
        outer[27] = 20;
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(
            PointGlyph(10, 20), inner, outer));
        font = WithHorizontalAdvances(font, 100, 333, 700);
        GlyphPointF[] points = Read(font, new FontReadOptions
        {
            AlignCompositePoints = true,
            UseHalfAdvanceWidthForVerticalPhantomX = true
        }).GetGlyph(2).GlyphPoints!;

        Assert.Equal(new float[] { 30, 30, 20, 20, 20 }, points.Select(point => point.X));
        Assert.Equal(new float[] { 60, 60, 40, 40, 40 }, points.Select(point => point.Y));
    }

    [Fact]
    public void AlignsChildToParentPhantomWithAnEmptyFirstComponent()
    {
        byte[] composite = Composite(false, 1, 0, 0x4000);
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(18), 1);
        SetBounds(composite, 10, 0, 10, 0);
        byte[] font = CompositeGlyphSafetyTests.Font([], PointGlyph(20, 20), composite);
        Glyph glyph = Read(font).GetGlyph(2);

        Assert.Single(glyph.GlyphPoints!);
        Assert.Equal(10, glyph.GlyphPoints![0].X);
        Assert.Equal(0, glyph.GlyphPoints[0].Y);
        Assert.Equal(new ushort[] { 0 }, glyph.EndPoints);
    }

    [Fact]
    public void AlignsTransformedChildOutlineToParentTopPhantom()
    {
        byte[] composite = Composite(false, 4, 0, 0x2000);
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(18), 1);
        SetBounds(composite, 0, 40, 20, 45);
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(
            PointGlyph(10, 20), PointGlyph(30, 40), composite));
        GlyphPointF[] points = Read(font).GetGlyph(2).GlyphPoints!;

        Assert.Equal(new float[] { 20, 0 }, points.Select(point => point.X));
        Assert.Equal(new float[] { 40, 45 }, points.Select(point => point.Y));
    }

    [Fact]
    public void ParentPhantomAttachmentSurvivesReducedSubsetAndRestore()
    {
        byte[] composite = Composite(false, 4, 0, 0x4000);
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(18), 1);
        SetBounds(composite, 0, 40, 20, 45);
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(
            PointGlyph(10, 20), PointGlyph(30, 40), composite, PointGlyph(50, 60)));
        var options = new FontReadOptions { AlignCompositePoints = true };
        Typeface face = Read(font, options);
        var subset = FontSubsetter.Subset(face, new HashSet<ushort> { 2 });
        ushort subsetId = subset.GlyphIdMap.TryGetValue(2, out ushort mapped) ? mapped : (ushort)2;
        Typeface subsetFace = Read(subset.FontData, options);
        GlyphPointF[] subsetPoints = subsetFace.GetGlyph(subsetId).GlyphPoints!;
        Assert.Equal(0, subsetPoints[1].X);
        Assert.Equal(45, subsetPoints[1].Y);

        var ticket = subsetFace.TrimDown();
        Assert.NotNull(ticket);
        subsetFace.RestoreUp(ticket, new MemoryStream(subset.FontData));
        subsetPoints = subsetFace.GetGlyph(subsetId).GlyphPoints!;
        Assert.Equal(0, subsetPoints[1].X);
        Assert.Equal(45, subsetPoints[1].Y);
    }

    [Fact]
    public void ParentVerticalPhantomAttachmentRequiresVerticalMetrics()
    {
        byte[] composite = Composite(false, 4, 0, 0x4000);
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(18), 1);
        byte[] font = CompositeGlyphSafetyTests.Font(
            PointGlyph(10, 20), PointGlyph(30, 40), composite);

        Assert.Throws<OpenFontNotSupportedException>(() => Read(font));
    }

    [Theory]
    [InlineData(4, 20)]
    [InlineData(5, -230)]
    public void AlignsTransformedChildHorizontalPhantoms(int point, int expectedX)
    {
        byte[] component = Composite(false, 0, point);
        SetBounds(component, point == 4 ? (short)20 : (short)-230, 40, 30, 55);
        var face = Read(CompositeGlyphSafetyTests.Font(RectangleGlyph(), component));
        Glyph glyph = face.GetGlyph(1);
        Assert.Equal(8, glyph.GlyphPoints!.Length);
        Assert.Equal(expectedX, glyph.GlyphPoints[4].X);
        Assert.Equal(50, glyph.GlyphPoints[4].Y);
        Assert.Equal(new ushort[] { 3, 7 }, glyph.EndPoints);
        Assert.Equal(10, face.GetGlyph(0).GlyphPoints![0].X);
    }

    [Fact]
    public void AppliesGeneralMatrixBeforeAligningChildPhantom()
    {
        byte[] record = new byte[30];
        BinaryPrimitives.WriteInt16BigEndian(record, -1);
        SetBounds(record, -10, 40, 30, 73);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(10), 0x22);
        record[14] = 10;
        record[15] = 20;
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(16), 0x80);
        record[21] = 4;
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(22), 0x2000);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(24), 0x1000);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(26), 0xc000);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(28), 0x4000);
        Glyph glyph = Read(CompositeGlyphSafetyTests.Font(RectangleGlyph(), record)).GetGlyph(1);
        Assert.Equal(new float[] { 0, 5, -5, -10 }, glyph.GlyphPoints![4..].Select(p => p.X));
        Assert.Equal(new float[] { 60, 62.5f, 72.5f, 70 }, glyph.GlyphPoints[4..].Select(p => p.Y));
    }

    [Theory]
    [InlineData(4, -3.5)]
    [InlineData(5, -253.5)]
    public void ChildPhantomsRespectNegativeBoundsAndBearings(int point, double expectedX)
    {
        byte[] rectangle = RectangleGlyph();
        SetBounds(rectangle, -10, 20, 0, 30);
        rectangle[14] = 0x27;
        byte[] component = Composite(false, 0, point);
        SetBounds(component, point == 4 ? (short)-4 : (short)-254, 40, 10, 55);
        var source = SfntInspector.Parse(CompositeGlyphSafetyTests.Font(rectangle, component));
        byte[] hmtx = source.Bytes("hmtx");
        BinaryPrimitives.WriteInt16BigEndian(hmtx.AsSpan(2), -7);
        var writer = new TtfWriter();
        foreach (var table in source.Directory)
            writer.AddTable(table.Tag, table.Tag == "hmtx" ? hmtx : source.Bytes(table.Tag));
        Glyph result = Read(writer.Build()).GetGlyph(1);
        Assert.Equal(expectedX, result.GlyphPoints![4].X);
        Assert.Equal(50, result.GlyphPoints[4].Y);
    }

    [Theory]
    [InlineData(6, 37.5)]
    [InlineData(7, 337.5)]
    public void AlignsChildVerticalPhantomsUsingSharedAdvance(int point, double expectedY)
    {
        byte[] component = Composite(false, 0, point);
        SetBounds(component, 20, point == 6 ? (short)37 : (short)40, 30, point == 6 ? (short)50 : (short)343);
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(RectangleGlyph(), component));
        Typeface face = Read(font);
        var glyph = face.GetGlyph(1);
        GlyphPointF[] points = glyph.GlyphPoints!;
        Assert.Equal(25, points[4].X);
        Assert.Equal(expectedY, points[4].Y);
        var ticket = face.TrimDown();
        Assert.NotNull(ticket);
        face.RestoreUp(ticket, new MemoryStream(font));
        Assert.Equal(expectedY, face.GetGlyph(1).GlyphPoints![4].Y);
    }

    [Theory]
    [InlineData(false, 6, 30d, 35d)]
    [InlineData(true, 6, -30.5d, 35d)]
    [InlineData(false, 7, 30d, 635d)]
    [InlineData(true, 7, -30.5d, 635d)]
    public void VerticalPhantomXCanUseHalfTheHorizontalAdvance(bool useHalfAdvance, int point,
        double expectedX, double expectedY)
    {
        byte[] component = Composite(false, 0, point, 0x4000);
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(RectangleGlyph(), component));
        font = WithHorizontalAdvances(font, 121, 121);
        var face = Read(font, new FontReadOptions
        {
            AlignCompositePoints = true,
            UseHalfAdvanceWidthForVerticalPhantomX = useHalfAdvance
        });

        GlyphPointF[] points = face.GetGlyph(1).GlyphPoints!;
        Assert.Equal(expectedX, points[4].X);
        Assert.Equal(expectedY, points[4].Y);
    }

    [Theory]
    [InlineData(false, 50d)]
    [InlineData(true, -10.5d)]
    public void TransformedVerticalPhantomUsesHalfAdvanceX(bool useHalfAdvance, double expectedY)
    {
        byte[] component = Composite(false, 0, 6, 0x4000);
        Array.Resize(ref component, 30);
        BinaryPrimitives.WriteUInt16BigEndian(component.AsSpan(16), 0x80);
        BinaryPrimitives.WriteUInt16BigEndian(component.AsSpan(22), 0);
        BinaryPrimitives.WriteUInt16BigEndian(component.AsSpan(24), 0x4000);
        BinaryPrimitives.WriteUInt16BigEndian(component.AsSpan(26), 0xc000);
        BinaryPrimitives.WriteUInt16BigEndian(component.AsSpan(28), 0);
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(RectangleGlyph(), component));
        font = WithHorizontalAdvances(font, 121, 121);
        var face = Read(font, new FontReadOptions
        {
            AlignCompositePoints = true,
            UseHalfAdvanceWidthForVerticalPhantomX = useHalfAdvance
        });

        GlyphPointF[] points = face.GetGlyph(1).GlyphPoints!;
        Assert.Equal(25, points[4].X);
        Assert.Equal(expectedY, points[4].Y);
    }

    [Theory]
    [InlineData(false, -126.5d)]
    [InlineData(true, -10d)]
    public void VerticalPhantomHalfAdvanceUsesNestedMetricSource(bool useMyMetrics, double expectedX)
    {
        byte[] inner = Composite(false, 0, 0);
        if (useMyMetrics)
            BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(16), 0x208);
        SetBounds(inner, 20, 40, 30, 50);
        byte[] outer = Composite(false, 0, 10, 0x4000);
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(18), 1);
        outer[21] = 10;
        byte[] font = WithVerticalMetrics(
            CompositeGlyphSafetyTests.Font(RectangleGlyph(), inner, outer));
        font = WithHorizontalAdvances(font, 100, 333, 700);
        Typeface face = Read(font, new FontReadOptions
        {
            AlignCompositePoints = true,
            UseHalfAdvanceWidthForVerticalPhantomX = true
        });

        Assert.Equal(expectedX, face.GetGlyph(2).GlyphPoints![4].X);
    }

    [Fact]
    public void VerticalPhantomXCompatibilitySurvivesSubsettingAndRestore()
    {
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(
            RectangleGlyph(), Composite(false, 0, 6, 0x4000)));
        font = WithHorizontalAdvances(font, 121, 121);
        var options = new FontReadOptions
        {
            AlignCompositePoints = true,
            UseHalfAdvanceWidthForVerticalPhantomX = true
        };
        Typeface face = Read(font, options);
        var subset = FontSubsetter.Subset(face, new HashSet<ushort> { 1 });
        Typeface subsetFace = Read(subset.FontData, options);
        ushort subsetId = subset.GlyphIdMap.Count == 0 ? (ushort)1 : subset.GlyphIdMap[1];
        Assert.Equal(-30.5, subsetFace.GetGlyph(subsetId).GlyphPoints![4].X);

        var ticket = subsetFace.TrimDown();
        Assert.NotNull(ticket);
        subsetFace.RestoreUp(ticket, new MemoryStream(subset.FontData));
        Assert.Equal(-30.5, subsetFace.GetGlyph(subsetId).GlyphPoints![4].X);
    }

    [Fact]
    public void ModifiedRobotoVerticalPhantomXUsesHalfAdvanceWhenRequested()
    {
        byte[] font = RobotoWithVerticalChildPhantomAttachment();
        Typeface zeroFace = Read(font, new FontReadOptions { AlignCompositePoints = true });
        Typeface halfAdvanceFace = Read(font, new FontReadOptions
        {
            AlignCompositePoints = true,
            UseHalfAdvanceWidthForVerticalPhantomX = true
        });
        Glyph zeroX = zeroFace.GetGlyph(31);
        Glyph halfAdvanceX = halfAdvanceFace.GetGlyph(31);
        var tables = SfntInspector.Parse(font);
        ushort child = SfntInspector.U16(tables.Bytes("glyf"), (int)tables.Loca()[31] + 20);
        ushort advance = zeroFace.GetAdvanceWidthFromGlyphIndex(child);
        GlyphPointF[] zeroPoints = zeroX.GlyphPoints!;
        GlyphPointF[] halfPoints = halfAdvanceX.GlyphPoints!;

        Assert.Equal(19, zeroPoints.Length);
        Assert.Equal(zeroPoints.Length, halfPoints.Length);
        for (int i = 0; i < zeroPoints.Length; i++)
        {
            double expectedXDelta = i < 10 ? 0 : -advance / 2d;
            Assert.Equal(expectedXDelta, halfPoints[i].X - zeroPoints[i].X);
            Assert.Equal(zeroPoints[i].Y, halfPoints[i].Y);
        }
    }

    [Fact]
    public void HalfAdvanceVerticalPhantomXRequiresPointAlignment()
    {
        byte[] font = CompositeGlyphSafetyTests.Font(RectangleGlyph(), Composite(false, 0, 6));
        Assert.Throws<ArgumentException>(() => new OpenFontReader().ReadWithOptions(
            new MemoryStream(font), new FontReadOptions { UseHalfAdvanceWidthForVerticalPhantomX = true }));
    }

    [Fact]
    public void VerticalPhantomsUseTailBearingsAndLastAdvance()
    {
        byte[] component = Composite(false, 0, 6);
        BinaryPrimitives.WriteUInt16BigEndian(component.AsSpan(18), 1);
        SetBounds(component, 20, 31, 30, 50);
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(RectangleGlyph(), RectangleGlyph(), component));
        Assert.Equal(31.5, Read(font).GetGlyph(2).GlyphPoints![4].Y);
    }

    [Fact]
    public void VerticalPhantomsSurviveReducedSubsetAndRestore()
    {
        byte[] component = Composite(false, 0, 6);
        SetBounds(component, 20, 37, 30, 50);
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(RectangleGlyph(), PointGlyph(3, 5), component));
        Typeface face = Read(font);
        Assert.Equal(37.5, face.GetGlyph(2).GlyphPoints![4].Y);
        var subset = FontSubsetter.Subset(face, new HashSet<ushort> { 2 });
        var tables = SfntInspector.Parse(subset.FontData);
        byte[] vhea = tables.Bytes("vhea");
        Assert.Equal((ushort)2, SfntInspector.U16(vhea, 34));
        Assert.Equal((ushort)600, SfntInspector.U16(vhea, 10));
        Assert.Equal(-5, BinaryPrimitives.ReadInt16BigEndian(vhea.AsSpan(12)));
        Assert.Equal(587, BinaryPrimitives.ReadInt16BigEndian(vhea.AsSpan(14)));
        Assert.Equal(13, BinaryPrimitives.ReadInt16BigEndian(vhea.AsSpan(16)));
        byte[] metrics = tables.Bytes("vmtx");
        Assert.Equal(new byte[] { 0x02, 0x58, 0xff, 0xfb, 0x02, 0x58, 0, 0 }, metrics);
        ushort id = subset.GlyphIdMap[2];
        Typeface reloaded = Read(subset.FontData);
        Assert.Equal(37.5, reloaded.GetGlyph(id).GlyphPoints![4].Y);
        var ticket = reloaded.TrimDown();
        Assert.NotNull(ticket);
        reloaded.RestoreUp(ticket, new MemoryStream(subset.FontData));
        Assert.Equal(37.5, reloaded.GetGlyph(id).GlyphPoints![4].Y);
        Assert.False(SfntInspector.Parse(FontSubsetter.Subset(font, new HashSet<ushort> { 2 }).FontData)
            .Directory.Any(t => t.Tag == "vmtx"));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(3, false)]
    [InlineData(1, true)]
    public void InvalidVerticalMetricsAreRejectedWhenNeeded(ushort count, bool truncate)
    {
        byte[] component = Composite(false, 0, 6);
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(RectangleGlyph(), component), count, truncate);
        Assert.Throws<InvalidDataException>(() => Read(font));
    }

    [Fact]
    public void UnusedInvalidVerticalMetricsDoNotChangeHorizontalAttachment()
    {
        byte[] component = Composite(false, 0, 4);
        SetBounds(component, 20, 40, 30, 55);
        byte[] font = WithVerticalMetrics(CompositeGlyphSafetyTests.Font(RectangleGlyph(), component), 0);
        Assert.Equal(20, Read(font).GetGlyph(1).GlyphPoints![4].X);
    }

    [Fact]
    public void MissingOrSkippedVerticalMetricsAreRejected()
    {
        byte[] component = Composite(false, 0, 6);
        byte[] font = CompositeGlyphSafetyTests.Font(RectangleGlyph(), component);
        Assert.Throws<OpenFontNotSupportedException>(() => Read(font));
        byte[] withVertical = WithVerticalMetrics(font);
        Assert.Throws<OpenFontNotSupportedException>(() => new OpenFontReader().ReadWithOptions(
            new MemoryStream(withVertical), new FontReadOptions
            {
                AlignCompositePoints = true,
                SkipTableGroups = FontTableGroups.VerticalMetrics
            }));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(3, false)]
    [InlineData(1, true)]
    public void InvalidHorizontalMetricsAreRejectedInAlignmentMode(ushort count, bool truncate)
    {
        byte[] component = Composite(false, 0, 4);
        var source = SfntInspector.Parse(CompositeGlyphSafetyTests.Font(RectangleGlyph(), component));
        byte[] hhea = source.Bytes("hhea");
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), count);
        byte[] hmtx = source.Bytes("hmtx");
        var writer = new TtfWriter();
        foreach (var table in source.Directory)
            writer.AddTable(table.Tag, table.Tag == "hhea" ? hhea
                : table.Tag == "hmtx" && truncate ? hmtx[..4] : source.Bytes(table.Tag));
        Assert.Throws<InvalidDataException>(() => Read(writer.Build()));
    }

    [Fact]
    public void MissingHorizontalMetricsAreRejectedWhenPhantomsNeedThem()
    {
        byte[] component = Composite(false, 0, 4);
        var source = SfntInspector.Parse(CompositeGlyphSafetyTests.Font(RectangleGlyph(), component));
        var writer = new TtfWriter();
        foreach (var table in source.Directory)
            if (table.Tag != "hmtx")
                writer.AddTable(table.Tag, source.Bytes(table.Tag));
        Assert.Throws<OpenFontNotSupportedException>(() => Read(writer.Build()));
    }

    [Theory]
    [InlineData(false, 20)]
    [InlineData(true, 30)]
    public void NestedMetricSourceControlsChildPhantomsWithoutChangingLayoutMetrics(bool useMyMetrics, int expectedX)
    {
        byte[] inner = Composite(false, 0, 0);
        SetBounds(inner, 20, 40, 30, 50);
        if (useMyMetrics)
            BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(10), 0x222);
        byte[] outer = Composite(false, 0, 8, 0x4000);
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(18), 1);
        SetBounds(outer, 20, 40, useMyMetrics ? (short)40 : (short)30, 90);
        byte[] font = CompositeGlyphSafetyTests.Font(RectangleGlyph(), inner, outer);
        Typeface face = Read(font);
        Assert.Equal(expectedX, face.GetGlyph(2).GlyphPoints![4].X);
        Assert.Equal(80, face.GetGlyph(2).GlyphPoints![4].Y);
        Assert.Equal((ushort)500, face.GetAdvanceWidthFromGlyphIndex(2));
        var ticket = face.TrimDown();
        Assert.NotNull(ticket);
        face.RestoreUp(ticket, new MemoryStream(font));
        Assert.Equal(expectedX, face.GetGlyph(2).GlyphPoints![4].X);
    }

    [Theory]
    [InlineData(false, 122)]
    [InlineData(true, 115)]
    public void MetricSourceUsesUntransformedUnhintedComponentPhantoms(bool useMyMetrics, int expectedX)
    {
        byte[] inner = new byte[26];
        BinaryPrimitives.WriteInt16BigEndian(inner, -1);
        SetBounds(inner, 10, 20, 110, 80);
        BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(10), (ushort)(0x62 | (useMyMetrics ? 0x200 : 0)));
        inner[14] = 100;
        inner[15] = 50;
        BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(16), 0x2000);
        BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(18), 0x4000);
        BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(20), 2);
        byte[] outer = Composite(false, 0, 8, 0x4000);
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(18), 1);
        SetBounds(outer, 20, 40, useMyMetrics ? (short)120 : (short)127, 120);
        var source = SfntInspector.Parse(CompositeGlyphSafetyTests.Font(RectangleGlyph(), inner, outer));
        byte[] hmtx = source.Bytes("hmtx");
        BinaryPrimitives.WriteInt16BigEndian(hmtx.AsSpan(4), 7);
        var writer = new TtfWriter();
        foreach (var table in source.Directory)
            writer.AddTable(table.Tag, table.Tag == "hmtx" ? hmtx : source.Bytes(table.Tag));
        Glyph result = Read(writer.Build()).GetGlyph(2);
        Assert.Equal(expectedX, result.GlyphPoints![4].X);
        Assert.Equal(110, result.GlyphPoints[4].Y);
    }

    [Fact]
    public void LastMetricFlagDeterminesNestedCompositePhantoms()
    {
        byte[] inner = new byte[28];
        BinaryPrimitives.WriteInt16BigEndian(inner, -1);
        SetBounds(inner, 3, 5, 20, 30);
        BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(10), 0x222);
        BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(16), 0x222);
        BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(18), 1);
        BinaryPrimitives.WriteUInt16BigEndian(inner.AsSpan(22), 2);
        byte[] outer = Composite(false, 0, 9, 0x4000);
        BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(18), 2);
        SetBounds(outer, 20, 40, 37, 70);
        var source = SfntInspector.Parse(CompositeGlyphSafetyTests.Font(RectangleGlyph(), PointGlyph(3, 5), inner, outer));
        byte[] hmtx = source.Bytes("hmtx");
        BinaryPrimitives.WriteInt16BigEndian(hmtx.AsSpan(6), 2);
        var writer = new TtfWriter();
        foreach (var table in source.Directory)
            writer.AddTable(table.Tag, table.Tag == "hmtx" ? hmtx : source.Bytes(table.Tag));
        Glyph result = Read(writer.Build()).GetGlyph(3);
        Assert.Equal(27, result.GlyphPoints![4].X);
        Assert.Equal(60, result.GlyphPoints[4].Y);
    }

    [Fact]
    public void RobotoChildPhantomAttachmentSurvivesSubsettingAndRestore()
    {
        byte[] font = RobotoWithChildPhantomAttachment();
        Typeface face = Read(font);
        int[] xs = [111, 111, 168, 282, 341, 341, 341, 282, 168, 111, 245, 140, 234, 238, 238, 419, 419, 419, 320];
        int[] ys = [980, 1028, 1092, 1092, 1028, 980, 934, 872, 872, 934, 690, 762, 893, 1032, 1199, 1199, 1054, 953, 751];
        void Check(Typeface actual, ushort id)
        {
            Glyph glyph = actual.GetGlyph(id);
            Assert.Equal(xs, glyph.GlyphPoints!.Select(p => (int)p.X));
            Assert.Equal(ys, glyph.GlyphPoints!.Select(p => (int)p.Y));
            Assert.Equal(new ushort[] { 9, 18 }, glyph.EndPoints);
            Assert.Equal((ushort)433, actual.GetAdvanceWidthFromGlyphIndex(id));
        }
        Check(face, 31);
        var subset = FontSubsetter.Subset(face, new HashSet<ushort> { 31 });
        Typeface subsetFace = Read(subset.FontData);
        ushort id = subset.GlyphIdMap[31];
        Check(subsetFace, id);
        var ticket = subsetFace.TrimDown();
        Assert.NotNull(ticket);
        subsetFace.RestoreUp(ticket, new MemoryStream(subset.FontData));
        Check(subsetFace, id);
    }

    [Fact]
    public void FirstComponentCannotAttachToAnUnbuiltParent()
    {
        byte[] composite = Composite(false, 0, 0);
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(10), 0x20);
        byte[] font = CompositeGlyphSafetyTests.Font(PointGlyph(), composite);
        Assert.Throws<InvalidDataException>(() => Read(font));
    }

    [Fact]
    public void AttachedOutlineBoundsOutsideTrueTypeRangeAreRejected()
    {
        byte[] point = [0, 1, 0x7f, 0xf8, 0, 0, 0x7f, 0xf8, 0, 0,
            0, 0, 0, 0, 0x21, 0x7f, 0xf8, 0];
        byte[] font = CompositeGlyphSafetyTests.Font(point, Composite(false, 0, 0));
        Assert.Throws<InvalidDataException>(() => Read(font));
    }

    [Fact]
    public void RobotoDerivedAttachmentMatchesFontToolsAndSubsetting()
    {
        byte[] font = RobotoWithPointAttachment();
        var face = Read(font);
        int[] xs = [111, 111, 168, 282, 341, 341, 341, 282, 168, 111, 111, 6, 100, 104, 104, 285, 285, 285, 186];
        int[] ys = [980, 1028, 1092, 1092, 1028, 980, 934, 872, 872, 934, 980, 1052, 1183, 1322, 1489, 1489, 1344, 1243, 1041];
        bool[] onCurve = [true, false, false, false, false, true, false, false, false, false,
            true, true, false, true, true, true, true, false, false];
        var glyph = face.GetGlyph(31);
        Assert.Equal(new ushort[] { 9, 18 }, glyph.EndPoints);
        Assert.Equal(xs, glyph.GlyphPoints!.Select(p => (int)p.X));
        Assert.Equal(ys, glyph.GlyphPoints!.Select(p => (int)p.Y));
        var field = typeof(GlyphPointF).GetField("onCurve", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Equal(onCurve, glyph.GlyphPoints!.Select(p => (bool)field.GetValue(p)!));
        Assert.Equal((ushort)433, face.GetAdvanceWidthFromGlyphIndex(31));

        var subset = FontSubsetter.Subset(face, new HashSet<ushort> { 31 });
        var readSubset = Read(subset.FontData);
        var subsetGlyph = readSubset.GetGlyph(subset.GlyphIdMap[31]);
        Assert.Equal(xs, subsetGlyph.GlyphPoints!.Select(p => (int)p.X));
        Assert.Equal(ys, subsetGlyph.GlyphPoints!.Select(p => (int)p.Y));
    }

    [Fact]
    public void PointAlignmentWorksWithUnicodeAndSelectiveLoading()
    {
        byte[] font = RobotoWithPointAttachment();
        var face = new OpenFontReader().ReadWithOptions(new MemoryStream(font), new FontReadOptions
        {
            AlignCompositePoints = true,
            CharacterMapMode = CharacterMapMode.Unicode,
            SkipTableGroups = FontTableGroups.AdvancedLayout
        });
        Assert.NotNull(face);
        Assert.True(face.WasTableSkipped("GPOS"));
        Assert.Equal((ushort)31, face.GetGlyphIndex(';'));
        Assert.Equal(111, face.GetGlyph(31).GlyphPoints![10].X);
        Assert.Equal(980, face.GetGlyph(31).GlyphPoints![10].Y);
    }

    private static Typeface Read(byte[] data, FontReadOptions? options = null)
        => new OpenFontReader().ReadWithOptions(new MemoryStream(data), options ?? Options)
           ?? throw new InvalidDataException("Font failed to load.");

    private static byte[] PointGlyph(byte x = 10, byte y = 20)
        => [0, 1, 0, x, 0, y, 0, x, 0, y, 0, 0, 0, 0, 0x37, x, y, 0];

    private static byte[] TwoPointGlyph()
        => [0, 1, 0, 11, 0, 21, 0, 13, 0, 24, 0, 1, 0, 0, 0x37, 0x37, 11, 2, 21, 3];

    private static byte[] RectangleGlyph()
        => [0, 1, 0, 10, 0, 20, 0, 20, 0, 30, 0, 3, 0, 0,
            0x37, 0x33, 0x35, 0x23, 10, 10, 10, 20, 10, 0];

    private static void SetBounds(byte[] glyph, short minX, short minY, short maxX, short maxY)
    {
        BinaryPrimitives.WriteInt16BigEndian(glyph.AsSpan(2), minX);
        BinaryPrimitives.WriteInt16BigEndian(glyph.AsSpan(4), minY);
        BinaryPrimitives.WriteInt16BigEndian(glyph.AsSpan(6), maxX);
        BinaryPrimitives.WriteInt16BigEndian(glyph.AsSpan(8), maxY);
    }

    private static byte[] WithVerticalMetrics(byte[] font, ushort longMetrics = 1, bool truncate = false)
    {
        var source = SfntInspector.Parse(font);
        byte[] vhea = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(vhea, 0x10000);
        BinaryPrimitives.WriteUInt16BigEndian(vhea.AsSpan(34), longMetrics);
        int glyphCount = SfntInspector.U16(source.Bytes("maxp"), 4);
        byte[] vmtx = new byte[truncate ? 4 : 4 + (glyphCount - 1) * 2];
        BinaryPrimitives.WriteUInt16BigEndian(vmtx, 600);
        BinaryPrimitives.WriteInt16BigEndian(vmtx.AsSpan(2), -5);
        if (glyphCount > 2 && !truncate)
            BinaryPrimitives.WriteInt16BigEndian(vmtx.AsSpan(4), 7);
        var writer = new TtfWriter();
        foreach (var table in source.Directory)
            writer.AddTable(table.Tag, source.Bytes(table.Tag));
        writer.AddTable("vhea", vhea);
        writer.AddTable("vmtx", vmtx);
        return writer.Build();
    }

    private static byte[] WithHorizontalAdvances(byte[] font, params ushort[] advances)
    {
        var source = SfntInspector.Parse(font);
        int glyphCount = SfntInspector.U16(source.Bytes("maxp"), 4);
        if (advances.Length != glyphCount)
            throw new ArgumentException("An advance is required for every glyph.", nameof(advances));
        byte[] hhea = source.Bytes("hhea");
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), (ushort)glyphCount);
        byte[] hmtx = new byte[glyphCount * 4];
        for (int i = 0; i < glyphCount; i++)
            BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(i * 4), advances[i]);
        var writer = new TtfWriter();
        foreach (var table in source.Directory)
            writer.AddTable(table.Tag, table.Tag == "hhea" ? hhea
                : table.Tag == "hmtx" ? hmtx : source.Bytes(table.Tag));
        return writer.Build();
    }

    private static byte[] CompositeWithEarlyInstructions()
    {
        byte[] record = new byte[28];
        BinaryPrimitives.WriteInt16BigEndian(record, -1);
        BinaryPrimitives.WriteInt16BigEndian(record.AsSpan(2), 10);
        BinaryPrimitives.WriteInt16BigEndian(record.AsSpan(4), 20);
        BinaryPrimitives.WriteInt16BigEndian(record.AsSpan(6), 10);
        BinaryPrimitives.WriteInt16BigEndian(record.AsSpan(8), 20);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(10), 0x122);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(16), 2);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(22), 3);
        record[24] = 0xb0;
        record[25] = 1;
        record[26] = 0x21;
        return record;
    }

    private static void AssertNestedReference(Typeface face, ushort glyphId)
    {
        float[] xs = [-39, -42, -45, -42, -42, -44, -42, -44, -43, -44];
        float[] ys = [24, 26, 25, 26, 26, 23, 21.5f, 23, 24.5f, 23];
        bool[] onCurve = [true, false, true, false, true, false, true, false, true, false];
        var glyph = face.GetGlyph(glyphId);
        Assert.Equal(new ushort[] { 1, 3, 5, 7, 9 }, glyph.EndPoints);
        Assert.Equal(xs, glyph.GlyphPoints!.Select(p => p.X));
        Assert.Equal(ys, glyph.GlyphPoints!.Select(p => p.Y));
        var field = typeof(GlyphPointF).GetField("onCurve", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Equal(onCurve, glyph.GlyphPoints!.Select(p => (bool)field.GetValue(p)!));
    }

    private static byte[] NestedFixture()
    {
        byte[] simple = TwoPointGlyph();
        simple[15] = 0x36;
        byte[] first =
        [
            0xff, 0xff, 0, 21, 0, 41, 0, 23, 0, 47,
            0, 0x22, 0, 0, 10, 20,
            0, 0x40, 0, 0, 1, 1, 0x20, 0, 0xc0, 0
        ];
        byte[] second =
        [
            0xff, 0xff, 0xff, 0xd3, 0, 23, 0xff, 0xd9, 0, 26,
            0, 0xa2, 0, 2, 2, 3, 0, 0, 0x40, 0, 0xc0, 0, 0, 0,
            0, 8, 0, 0, 3, 0, 0xc0, 0
        ];
        byte[] third =
        [
            0xff, 0xff, 0xff, 0xd3, 0, 21, 0xff, 0xd9, 0, 26,
            0, 0x22, 0, 3, 0, 0,
            0, 0x40, 0, 2, 5, 3, 0xc0, 0, 0x20, 0
        ];
        var source = SfntInspector.Parse(CompositeGlyphSafetyTests.Font(simple, PointGlyph(4, 5), first, second, third));
        byte[] head = source.Bytes("head");
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(36), -45);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(38), 5);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(40), 23);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(42), 47);
        byte[] hhea = source.Bytes("hhea");
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(10), 500);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(14), 494);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(16), 6);
        var writer = new TtfWriter();
        foreach (var table in source.Directory)
            writer.AddTable(table.Tag, table.Tag == "head" ? head : table.Tag == "hhea" ? hhea : source.Bytes(table.Tag));
        return writer.Build();
    }

    private static byte[] Composite(bool words, int parent, int child, ushort scale = 0x2000)
    {
        byte[] record = new byte[words ? 26 : 24];
        BinaryPrimitives.WriteInt16BigEndian(record, -1);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(10), 0x22);
        record[14] = 10;
        record[15] = 20;
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(16), (ushort)(8 | (words ? 1 : 0)));
        int offset = 20;
        if (words)
        {
            BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(offset), (ushort)parent);
            BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(offset + 2), (ushort)child);
            offset += 4;
        }
        else
        {
            record[offset++] = (byte)parent;
            record[offset++] = (byte)child;
        }
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(offset), scale);
        return record;
    }

    private static byte[] RobotoWithPointAttachment()
    {
        var source = SfntInspector.Parse(FontFiles.Bytes(FontFiles.RobotoRegular));
        byte[] glyf = source.Bytes("glyf");
        int start = (int)source.Loca()[31];
        int second = start + 18;
        Assert.Equal((ushort)0x0106, SfntInspector.U16(glyf, second));
        BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(second), 0x0104);
        glyf[second + 4] = glyf[second + 5] = 0;
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 2), 6);
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 4), 872);
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 6), 341);
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 8), 1489);
        var writer = new TtfWriter();
        foreach (var table in source.Directory)
            writer.AddTable(table.Tag, table.Tag == "glyf" ? glyf : source.Bytes(table.Tag));
        return writer.Build();
    }

    private static byte[] RobotoWithChildPhantomAttachment()
    {
        var source = SfntInspector.Parse(FontFiles.Bytes(FontFiles.RobotoRegular));
        byte[] glyf = source.Bytes("glyf");
        int start = (int)source.Loca()[31];
        int second = start + 18;
        Assert.Equal((ushort)0x0106, SfntInspector.U16(glyf, second));
        BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(second), 0x0104);
        glyf[second + 4] = 0;
        glyf[second + 5] = 9;
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 2), 111);
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 4), 690);
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 6), 419);
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 8), 1199);
        byte[] head = source.Bytes("head");
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(16), (ushort)(SfntInspector.U16(head, 16) & ~2));
        var writer = new TtfWriter();
        foreach (var table in source.Directory)
            writer.AddTable(table.Tag, table.Tag == "glyf" ? glyf : table.Tag == "head" ? head : source.Bytes(table.Tag));
        return writer.Build();
    }

    private static byte[] RobotoWithVerticalChildPhantomAttachment()
    {
        var source = SfntInspector.Parse(FontFiles.Bytes(FontFiles.RobotoRegular));
        byte[] glyf = source.Bytes("glyf");
        int start = (int)source.Loca()[31];
        int second = start + 18;
        Assert.Equal((ushort)0x0106, SfntInspector.U16(glyf, second));
        BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(second), 0x0104);
        glyf[second + 4] = 0;
        glyf[second + 5] = 11;
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 2), 111);
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 4), 690);
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 6), 419);
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start + 8), 1199);
        byte[] head = source.Bytes("head");
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(16), (ushort)(SfntInspector.U16(head, 16) & ~2));
        var writer = new TtfWriter();
        foreach (var table in source.Directory)
            writer.AddTable(table.Tag, table.Tag == "glyf" ? glyf : table.Tag == "head" ? head : source.Bytes(table.Tag));
        return WithVerticalMetrics(writer.Build());
    }
}
