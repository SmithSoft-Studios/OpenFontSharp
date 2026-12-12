using System.Buffers.Binary;
using System.Text;
using OpenFontSharp.Subsetting;
using OpenFontSharp.Tables;
using OpenFontSharp.Tests.Subsetting;

namespace OpenFontSharp.Tests;

public class NameTableTests
{
    static NameTableTests()
    {
        Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
    }

    [Fact]
    public void NameRecordsPreferWindowsUsEnglishAndExposeDecodedRecords()
    {
        var records = new[]
        {
            (Platform: (ushort)1, Encoding: (ushort)0, Language: (ushort)0, NameId: (ushort)1, Value: Encoding.GetEncoding(10000).GetBytes("Mac Family")),
            (Platform: (ushort)3, Encoding: (ushort)1, Language: (ushort)0x0809, NameId: (ushort)1, Value: Encoding.BigEndianUnicode.GetBytes("British Family")),
            (Platform: (ushort)3, Encoding: (ushort)1, Language: (ushort)0x0409, NameId: (ushort)1, Value: Encoding.BigEndianUnicode.GetBytes("English Family")),
            (Platform: (ushort)0, Encoding: (ushort)10, Language: (ushort)0, NameId: (ushort)1, Value: Encoding.BigEndianUnicode.GetBytes("Unicode Family")),
            (Platform: (ushort)3, Encoding: (ushort)2, Language: (ushort)0x0411, NameId: (ushort)1, Value: Encoding.UTF8.GetBytes("Legacy Family"))
        };

        Typeface face = LoadNameTable(BuildNameTable(records));

        face.Name.Should().Be("English Family");
        face.GetNameEntry().NameRecords.Should().HaveCount(5);
        face.GetNameEntry().NameRecords[0].PlatformId.Should().Be((ushort)1);
        face.GetNameEntry().NameRecords[0].Value.Should().Be("Mac Family");
        face.GetNameEntry().NameRecords[3].Value.Should().Be("Unicode Family");
        face.GetNameEntry().NameRecords[4].Value.Should().BeNull();
    }

    [Fact]
    public void NameRecordsDecodePlatform0AndPlatform3UnicodeAsUtf16Be()
    {
        var records = new[]
        {
            (Platform: (ushort)0, Encoding: (ushort)0, Language: (ushort)0, NameId: (ushort)6, Value: Encoding.BigEndianUnicode.GetBytes("Unicode.Font")),
            (Platform: (ushort)3, Encoding: (ushort)10, Language: (ushort)0x0409, NameId: (ushort)6, Value: Encoding.BigEndianUnicode.GetBytes("Windows.Font"))
        };

        Typeface face = LoadNameTable(BuildNameTable(records));

        face.PostScriptName.Should().Be("Windows.Font");
        face.GetNameEntry().NameRecords.Select(r => r.Value)
            .Should().Equal("Unicode.Font", "Windows.Font");
    }

    [Fact]
    public void NameRecordsDecodeMacRomanAndSkipWindowsLegacyEncoding()
    {
        var records = new[]
        {
            (Platform: (ushort)1, Encoding: (ushort)0, Language: (ushort)0, NameId: (ushort)1, Value: Encoding.GetEncoding(10000).GetBytes("Macintosh Family")),
            (Platform: (ushort)3, Encoding: (ushort)4, Language: (ushort)0x0404, NameId: (ushort)1, Value: Encoding.UTF8.GetBytes("Legacy Family"))
        };

        Typeface face = LoadNameTable(BuildNameTable(records));

        face.Name.Should().Be("Macintosh Family");
        face.GetNameEntry().NameRecords[0].Value.Should().Be("Macintosh Family");
        face.GetNameEntry().NameRecords[1].Value.Should().BeNull();
    }

    [Fact]
    public void NameRecordsDecodeMacJapaneseThroughCodePagesProvider()
    {
        var records = new[]
        {
            (Platform: (ushort)1, Encoding: (ushort)1, Language: (ushort)11, NameId: (ushort)1,
             Value: Encoding.GetEncoding(10001).GetBytes("Japanese Family"))
        };

        Typeface face = LoadNameTable(BuildNameTable(records));

        face.Name.Should().Be("Japanese Family");
        face.GetNameEntry().NameRecords[0].Value.Should().Be("Japanese Family");
    }

    [Theory]
    [InlineData((ushort)2)]
    [InlineData((ushort)3)]
    [InlineData((ushort)4)]
    [InlineData((ushort)5)]
    [InlineData((ushort)6)]
    public void NameRecordsSkipAllWindowsLegacyEncodings(ushort encodingId)
    {
        var records = new[]
        {
            (Platform: (ushort)3, Encoding: encodingId, Language: (ushort)0x0409,
             NameId: (ushort)1, Value: Encoding.UTF8.GetBytes("Legacy Family"))
        };

        Typeface face = LoadNameTable(BuildNameTable(records));

        face.Name.Should().BeNull();
        face.GetNameEntry().NameRecords[0].Value.Should().BeNull();
    }

    [Fact]
    public void PreviewExposesPreferredNameAndRawRecords()
    {
        var records = new[]
        {
            (Platform: (ushort)3, Encoding: (ushort)1, Language: (ushort)0x0411, NameId: (ushort)1,
             Value: Encoding.BigEndianUnicode.GetBytes("Japanese")),
            (Platform: (ushort)3, Encoding: (ushort)1, Language: (ushort)0x0409, NameId: (ushort)1,
             Value: Encoding.BigEndianUnicode.GetBytes("English"))
        };
        byte[] font = ReplaceTable(FontFiles.Bytes(FontFiles.RobotoRegular), "name", BuildNameTable(records));

        var preview = new OpenFontReader().ReadPreview(new MemoryStream(font));

        preview.Should().NotBeNull();
        preview!.Name.Should().Be("English");
        preview.NameEntry!.NameRecords.Should().HaveCount(2);
        preview.NameEntry.NameRecords[1].Value.Should().Be("English");
    }

    [Fact]
    public void NameTableFormat1IsParsed()
    {
        var records = new[]
        {
            (Platform: (ushort)3, Encoding: (ushort)1, Language: (ushort)0x0409, NameId: (ushort)1, Value: Encoding.BigEndianUnicode.GetBytes("Format One Family"))
        };
        byte[] name = BuildNameTable(records, format: 1);

        Typeface face = LoadNameTable(name);

        face.Name.Should().Be("Format One Family");
        face.GetNameEntry().NameRecords.Should().ContainSingle();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(7)]
    public void MalformedNameTablesThrowInvalidData(int kind)
    {
        byte[] name = kind switch
        {
            0 => [0, 0, 0, 0],
            1 => [0, 1, 0, 1, 0, 6],
            _ => [0, 2, 0, 1, 0, 6]
        };
        if (kind == 2)
        {
            name = [0, 2, 0, 1, 0, 6];
            Assert.Throws<InvalidDataException>(() => LoadNameTable(name));
            return;
        }
        Assert.Throws<InvalidDataException>(() => LoadNameTable(name));
    }

    [Fact]
    public void UnsupportedNameTableFormatThrowsInvalidData()
    {
        Assert.Throws<InvalidDataException>(() => LoadNameTable([0, 2, 0, 0, 0, 6]));
    }

    private static Typeface LoadNameTable(byte[] name)
    {
        byte[] font = ReplaceTable(FontFiles.Bytes(FontFiles.RobotoRegular), "name", name);
        return FontFiles.Load(font);
    }

    private static byte[] BuildNameTable(
        (ushort Platform, ushort Encoding, ushort Language, ushort NameId, byte[] Value)[] records,
        ushort format = 0)
    {
        Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        int headerLength = format == 1 ? 8 : 6;
        int recordArrayLength = records.Length * 12;
        int languageTagCountLength = format == 1 ? 0 : 0;
        int storageOffset = headerLength + recordArrayLength + languageTagCountLength;
        using var output = new MemoryStream();
        WriteU16(output, format);
        WriteU16(output, (ushort)records.Length);
        WriteU16(output, (ushort)storageOffset);
        if (format == 1)
            WriteU16(output, 0);

        int stringPos = 0;
        foreach (var record in records)
        {
            WriteU16(output, record.Platform);
            WriteU16(output, record.Encoding);
            WriteU16(output, record.Language);
            WriteU16(output, record.NameId);
            WriteU16(output, (ushort)record.Value.Length);
            WriteU16(output, (ushort)stringPos);
            stringPos += record.Value.Length;
        }
        foreach (var record in records)
            output.Write(record.Value);
        return output.ToArray();
    }

    private static byte[] ReplaceTable(byte[] source, string tag, byte[] replacement)
    {
        var font = SfntInspector.Parse(source);
        var writer = new TtfWriter(font.SfntVersion);
        foreach (var table in font.Directory)
            writer.AddTable(table.Tag, table.Tag == tag ? replacement : font.Bytes(table.Tag));
        return writer.Build();
    }

    private static void WriteU16(Stream output, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        output.Write(bytes);
    }
}
