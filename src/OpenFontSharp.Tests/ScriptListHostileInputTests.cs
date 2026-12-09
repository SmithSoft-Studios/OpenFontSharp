using System.Buffers.Binary;
using OpenFontSharp.Shaping;
using OpenFontSharp.Tests.Subsetting;

namespace OpenFontSharp.Tests;

public class ScriptListHostileInputTests
{
    [Theory]
    [InlineData("GSUB", false)]
    [InlineData("GSUB", true)]
    [InlineData("GPOS", false)]
    [InlineData("GPOS", true)]
    public void DuplicateScriptTagsAreRejected(string tag, bool preview)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int list = ScriptListOffset(font, tag);
        Assert.True(U16(font, list) >= 2);
        font.AsSpan(list + 2, 4).CopyTo(font.AsSpan(list + 8, 4));

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => Read(font, preview));
        Assert.Contains("duplicate", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("GSUB", 0)]
    [InlineData("GSUB", 65535)]
    [InlineData("GPOS", 0)]
    [InlineData("GPOS", 65535)]
    public void InvalidScriptListOffsetIsRejected(string tag, ushort offset)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int layout = Table(font, tag).Offset;
        WriteU16(font, layout + 4, offset);

        Assert.Throws<InvalidDataException>(() => Read(font, false));
        Assert.Throws<InvalidDataException>(() => Read(font, true));
    }

    [Theory]
    [InlineData("GSUB")]
    [InlineData("GPOS")]
    public void TruncatedScriptRecordsCannotReadBeyondLayout(string tag)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int list = ScriptListOffset(font, tag);
        WriteU16(font, list, ushort.MaxValue);

        Assert.Throws<InvalidDataException>(() => Read(font, false));
        Assert.Throws<InvalidDataException>(() => Read(font, true));
    }

    [Theory]
    [InlineData("GSUB", 0)]
    [InlineData("GSUB", 1)]
    [InlineData("GSUB", 65535)]
    [InlineData("GPOS", 0)]
    [InlineData("GPOS", 1)]
    [InlineData("GPOS", 65535)]
    public void InvalidScriptOffsetIsRejected(string tag, ushort offset)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int list = ScriptListOffset(font, tag);
        WriteU16(font, list + 6, offset);

        Assert.Throws<InvalidDataException>(() => Read(font, false));
        Assert.Throws<InvalidDataException>(() => Read(font, true));
    }

    [Theory]
    [InlineData("GSUB")]
    [InlineData("GPOS")]
    public void ScriptOffsetCannotPointPastLayoutEvenWhenBytesRemainInFont(string tag)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        Array.Resize(ref font, font.Length + 8);
        var layout = Table(font, tag);
        int list = ScriptListOffset(font, tag);
        int offset = layout.Offset + layout.Length - list - 2;
        Assert.InRange(offset, 1, ushort.MaxValue);
        Assert.True(layout.Offset + layout.Length < font.Length);
        WriteU16(font, list + 6, (ushort)offset);

        Assert.Throws<InvalidDataException>(() => Read(font, false));
    }

    [Theory]
    [InlineData("GSUB")]
    [InlineData("GPOS")]
    public void TruncatedLanguageRecordsAreRejected(string tag)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int list = ScriptListOffset(font, tag);
        int script = list + U16(font, list + 6);
        WriteU16(font, script + 2, ushort.MaxValue);

        Assert.Throws<InvalidDataException>(() => Read(font, false));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(65535)]
    public void InvalidDefaultLanguageOffsetIsRejected(ushort offset)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int list = ScriptListOffset(font, "GPOS");
        int script = list + U16(font, list + 6);
        WriteU16(font, script, offset);

        Assert.Throws<InvalidDataException>(() => Read(font, false));
        Assert.Throws<InvalidDataException>(() => Read(font, true));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(65535)]
    public void InvalidNamedLanguageOffsetIsRejected(ushort offset)
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int script = FindScript(font, "GSUB", "latn");
        Assert.True(U16(font, script + 2) > 0);
        WriteU16(font, script + 8, offset);

        Assert.Throws<InvalidDataException>(() => Read(font, false));
    }

    [Fact]
    public void TruncatedLanguageFeatureIndicesAreRejected()
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        int script = FindScript(font, "GSUB", "latn");
        int language = script + U16(font, script);
        WriteU16(font, language + 4, ushort.MaxValue);

        Assert.Throws<InvalidDataException>(() => Read(font, false));
    }

    [Fact]
    public void RealFontStillSupportsPreviewShapingAndSkippingLayout()
    {
        byte[] font = FontFiles.Bytes(FontFiles.RobotoRegular);
        Assert.NotNull(new OpenFontReader().ReadPreview(new MemoryStream(font)));
        Typeface face = FontFiles.Load(font);
        var shaped = BasicLatinShaper.Shape(face, "AV", new ShapingOptions { EnableGposPositioning = true });
        Assert.Equal(new ushort[] { 37, 58 }, shaped.GlyphIds);
        Assert.Equal(new int[] { 1249, 1303 }, shaped.Advances);
        Typeface skipped = new OpenFontReader().ReadWithOptions(new MemoryStream(font),
            new FontReadOptions { SkipTableGroups = FontTableGroups.AdvancedLayout })!;
        Assert.True(skipped.WasTableSkipped("GSUB"));
        Assert.Equal(face.GetGlyphIndex('A'), skipped.GetGlyphIndex('A'));
    }

    private static void Read(byte[] font, bool preview)
    {
        var reader = new OpenFontReader();
        if (preview)
            Assert.NotNull(reader.ReadPreview(new MemoryStream(font)));
        else
            Assert.NotNull(reader.Read(new MemoryStream(font)));
    }

    private static SfntInspector.Table Table(byte[] font, string tag) =>
        SfntInspector.Parse(font).Get(tag);

    private static int ScriptListOffset(byte[] font, string tag)
    {
        int layout = Table(font, tag).Offset;
        return layout + U16(font, layout + 4);
    }

    private static int FindScript(byte[] font, string tableTag, string scriptTag)
    {
        int list = ScriptListOffset(font, tableTag);
        byte[] tag = System.Text.Encoding.ASCII.GetBytes(scriptTag);
        for (int i = 0; i < U16(font, list); i++)
        {
            int record = list + 2 + i * 6;
            if (font.AsSpan(record, 4).SequenceEqual(tag))
                return list + U16(font, record + 4);
        }
        throw new InvalidOperationException("Script not found.");
    }

    private static ushort U16(byte[] font, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(offset));

    private static void WriteU16(byte[] font, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(offset), value);
}
