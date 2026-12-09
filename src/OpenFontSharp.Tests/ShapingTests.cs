using OpenFontSharp.Shaping;
using OpenFontSharp.Tables.AdvancedLayout;
using OpenFontSharp.Subsetting;
using OpenFontSharp.Tests.Subsetting;
using System.Reflection;

namespace OpenFontSharp.Tests;

/// <summary>
/// Tests for BasicLatinShaper and ScriptDetector within OpenFontSharp.
/// </summary>
public class ShapingTests
{
    private static Typeface LoadRoboto()
    {
        var reader = new OpenFontReader();
        var path = Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "Resources", "Fonts",
            "TTF", "Roboto", "Roboto-Regular.ttf");
        using var stream = File.OpenRead(path);
        var typeface = reader.Read(stream);
        Assert.NotNull(typeface);
        return typeface;
    }

    private static Typeface LoadFont(params string[] relative)
    {
        var path = Path.Combine(new[] { AppContext.BaseDirectory, "..", "..", "..", "Resources", "Fonts" }.Concat(relative).ToArray());
        using var stream = File.OpenRead(path);
        var typeface = new OpenFontReader().Read(stream);
        Assert.NotNull(typeface);
        return typeface;
    }

    [Theory]
    [InlineData("AV")]
    [InlineData("Hello")]
    [InlineData("Wa")]
    public void BasicLatinShaper_PlainText_KeepsCmapGlyphsWhenNoLigatureApplies(string text)
    {
        // Regression: every GSUB lookup used to be applied, not only the liga/clig features, which replaced
        // ordinary letters with unrelated alternate glyphs.
        foreach (var font in new[] { LoadFont("TTF", "Roboto", "Roboto-Regular.ttf"), LoadFont("TTF", "Shantell_Sans", "static", "ShantellSans-Regular.ttf") })
        {
            var expected = text.Select(c => font.GetGlyphIndex(c)).ToArray();

            var result = BasicLatinShaper.Shape(font, text);

            result.GlyphIds.Should().Equal(expected);
        }
    }

    [Fact]
    public void BasicLatinShaper_AppliesRobotoFfiLigature()
    {
        var result = BasicLatinShaper.Shape(LoadRoboto(), "office");

        result.GlyphIds.Should().Equal(83, 446, 71, 73);
        result.Advances.Should().Equal(1168, 1748, 1072, 1085);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LongLigatureTextPreservesGlyphsAndPositioning(bool gpos)
    {
        var face = LoadRoboto();
        const string unit = "office AV A\u0327 ";
        var options = new ShapingOptions { EnableGposPositioning = gpos };
        var expected = BasicLatinShaper.Shape(face, unit, options);
        var actual = BasicLatinShaper.Shape(face, string.Concat(Enumerable.Repeat(unit, 1024)), options);

        actual.GlyphIds.Should().Equal(Enumerable.Range(0, 1024).SelectMany(_ => expected.GlyphIds));
        actual.Advances.Should().Equal(Enumerable.Range(0, 1024).SelectMany(_ => expected.Advances));
        actual.XOffsets.Should().Equal(Enumerable.Range(0, 1024).SelectMany(_ => expected.XOffsets));
        actual.YOffsets.Should().Equal(Enumerable.Range(0, 1024).SelectMany(_ => expected.YOffsets));
        actual.RequiresComplexShaping.Should().BeFalse();
    }

    [Fact]
    public void GlyphSubstitutionBufferMatchesListForMixedEdits()
    {
        var type = typeof(BasicLatinShaper).GetNestedType("GlyphListAdapter", BindingFlags.NonPublic)!;
        var original = Enumerable.Range(0, 40).Select(i => (ushort)i).ToArray();
        var expected = original.ToList();
        var actual = (IGlyphIndexList)Activator.CreateInstance(type, original)!;
        var compact = type.GetMethod("Compact")!;
        var getBuffer = type.GetMethod("CompactAndGetBuffer")!;
        var random = new Random(7341);
        for (int step = 0; step < 1000; step++)
        {
            int kind = expected.Count == 0 ? 1 : random.Next(3);
            if (kind == 0)
            {
                int index = random.Next(expected.Count);
                ushort value = (ushort)random.Next(1000);
                expected[index] = value;
                actual.Replace(index, value);
            }
            else if (kind == 1)
            {
                int index = random.Next(expected.Count + 1);
                int remove = random.Next(Math.Min(5, expected.Count - index) + 1);
                ushort value = (ushort)random.Next(1000);
                expected.RemoveRange(index, remove);
                expected.Insert(index, value);
                actual.Replace(index, remove, value);
            }
            else
            {
                int index = random.Next(expected.Count);
                ushort[] values = Enumerable.Range(0, random.Next(6))
                    .Select(_ => (ushort)random.Next(1000)).ToArray();
                expected.RemoveAt(index);
                expected.InsertRange(index, values);
                actual.Replace(index, values);
            }
            Assert.Equal(expected.Count, actual.Count);
            Assert.Equal(expected, Enumerable.Range(0, actual.Count).Select(i => actual[i]));
            if (step % 71 == 0)
            {
                compact.Invoke(actual, null);
                Assert.Equal(expected, (ushort[])getBuffer.Invoke(actual, null)!);
            }
        }
        compact.Invoke(actual, null);
        Assert.Equal(expected, (ushort[])getBuffer.Invoke(actual, null)!);
        Assert.Throws<ArgumentOutOfRangeException>(() => actual[-1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => actual[actual.Count]);
        Assert.Throws<ArgumentOutOfRangeException>(() => actual.Replace(0, -1, 0));
        Assert.Throws<ArgumentException>(() => actual.Replace(0, actual.Count + 1, 0));
    }

    [Fact]
    public void LayoutRetentionIsOptIn()
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoRegular);
        Typeface face = FontFiles.Load(source);
        var used = new HashSet<ushort> { 0, 446 };
        foreach (char c in "office")
            used.Add(face.GetGlyphIndex(c));

        var retained = FontSubsetter.Subset(source, used,
            includeUnicodeCmap: false, includeLayoutTables: true);
        var omitted = FontSubsetter.Subset(source, used,
            includeUnicodeCmap: false, includeLayoutTables: false);

        SfntInspector.Parse(retained.FontData).Has("GSUB").Should().BeTrue();
        SfntInspector.Parse(omitted.FontData).Has("GSUB").Should().BeFalse();
    }

    [Fact]
    public void OptInLayoutRetention_PreservesRobotoLigatures()
    {
        byte[] sourceBytes = FontFiles.Bytes(FontFiles.RobotoRegular);
        Typeface source = FontFiles.Load(sourceBytes);
        var sourceShaped = BasicLatinShaper.Shape(source, "office");
        var retainedGlyphIds = new HashSet<ushort>(sourceShaped.GlyphIds);
        foreach (char c in "office")
            retainedGlyphIds.Add(source.GetGlyphIndex(c));
        var result = FontSubsetter.Subset(
            sourceBytes,
            retainedGlyphIds,
            includeUnicodeCmap: true,
            includeLayoutTables: true);

        SfntInspector.Parse(result.FontData).Has("GSUB").Should().BeTrue();
        Typeface subset = FontFiles.Load(result.FontData);
        var subsetShaped = BasicLatinShaper.Shape(subset, "office");
        subsetShaped.GlyphIds.Length.Should().Be(sourceShaped.GlyphIds.Length);
        subsetShaped.Advances.Should().Equal(sourceShaped.Advances);
    }

    [Fact]
    public async Task ConcurrentGposShapingReusesFeatureResults()
    {
        Typeface face = LoadFont("TTF", "Shantell_Sans", "static", "ShantellSans-Regular.ttf");
        var options = new ShapingOptions { EnableGposPositioning = true };
        ShapingResult expected = BasicLatinShaper.Shape(face, "AV office", options);

        Task<ShapingResult>[] tasks = Enumerable.Range(0, 32)
            .Select(_ => Task.Run(() => BasicLatinShaper.Shape(face, "AV office", options)))
            .ToArray();
        ShapingResult[] results = await Task.WhenAll(tasks);

        foreach (ShapingResult result in results)
        {
            result.GlyphIds.Should().Equal(expected.GlyphIds);
            result.Advances.Should().Equal(expected.Advances);
            result.XOffsets.Should().Equal(expected.XOffsets);
            result.YOffsets.Should().Equal(expected.YOffsets);
        }
    }

    [Fact]
    public void GlyphSubstitutionBufferReusesUnchangedGlyphArray()
    {
        var type = typeof(BasicLatinShaper).GetNestedType("GlyphListAdapter", BindingFlags.NonPublic)!;
        var glyphs = new ushort[] { 1, 2, 3 };
        var actual = Activator.CreateInstance(type, glyphs)!;

        var result = (ushort[])type.GetMethod("CompactAndGetBuffer")!.Invoke(actual, null)!;

        Assert.Same(glyphs, result);
    }

    [Fact]
    public void ScriptDetector_LatinText_DoesNotRequireComplexShaping()
    {
        ScriptDetector.RequiresComplexShaping("Hello World").Should().BeFalse();
    }

    [Fact]
    public void ScriptDetector_ArabicText_RequiresComplexShaping()
    {
        ScriptDetector.RequiresComplexShaping("مرحبا").Should().BeTrue();
    }

    [Fact]
    public void ScriptDetector_CyrillicText_DoesNotRequireComplexShaping()
    {
        ScriptDetector.RequiresComplexShaping("Привет").Should().BeFalse();
    }

    [Fact]
    public void BasicLatinShaper_SingleChar_ReturnsGlyphAndAdvance()
    {
        var typeface = LoadRoboto();
        var result = BasicLatinShaper.Shape(typeface, "A");

        result.GlyphIds.Should().HaveCount(1);
        result.Advances.Should().HaveCount(1);
        result.Advances[0].Should().BeGreaterThan(0);
        result.RequiresComplexShaping.Should().BeFalse();
    }

    [Fact]
    public void BasicLatinShaper_EmptyText_ReturnsEmptyResult()
    {
        var typeface = LoadRoboto();
        var result = BasicLatinShaper.Shape(typeface, "");

        result.GlyphIds.Should().BeEmpty();
        result.Advances.Should().BeEmpty();
    }

    [Fact]
    public void BasicLatinShaper_ComplexScript_FlagsRequiresComplexShaping()
    {
        var typeface = LoadRoboto();
        var result = BasicLatinShaper.Shape(typeface, "مرحبا");

        result.RequiresComplexShaping.Should().BeTrue();
    }
}
