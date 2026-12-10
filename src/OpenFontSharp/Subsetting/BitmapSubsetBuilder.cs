using System.Buffers.Binary;

namespace OpenFontSharp.Subsetting;

/// <summary>Builds the subset form for CBLC/CBDT bitmap-only fonts.</summary>
internal static class BitmapSubsetBuilder
{
    internal static (byte[] FontData, Dictionary<ushort, ushort> GlyphIdMap) Build(
        byte[] fontData,
        ISet<ushort> usedGlyphIds,
        bool includeUnicodeCmap)
    {
        ArgumentNullException.ThrowIfNull(fontData);
        ArgumentNullException.ThrowIfNull(usedGlyphIds);

        var tables = ReadTableDirectory(fontData);
        int glyphCount = ReadGlyphCount(fontData, tables);
        var retained = new SortedSet<ushort> { 0 };
        foreach (ushort glyph in usedGlyphIds)
            if (glyph < glyphCount)
                retained.Add(glyph);
        ushort[] glyphIds = retained.ToArray();
        var map = new Dictionary<ushort, ushort>(glyphIds.Length);
        for (int i = 0; i < glyphIds.Length; i++)
            map[glyphIds[i]] = (ushort)i;

        if (!tables.TryGetValue("CBLC", out var cblcEntry) ||
            !tables.TryGetValue("CBDT", out var cbdtEntry))
            throw new NotSupportedException("A bitmap subset requires CBLC and CBDT tables.");
        if (!tables.TryGetValue("head", out _) ||
            !tables.TryGetValue("hhea", out _) ||
            !tables.TryGetValue("hmtx", out _) ||
            !tables.TryGetValue("maxp", out _))
            throw new InvalidDataException("The bitmap font lacks required metrics tables.");

        byte[] cblc = fontData.AsSpan(cblcEntry.Offset, cblcEntry.Length).ToArray();
        byte[] cbdt = fontData.AsSpan(cbdtEntry.Offset, cbdtEntry.Length).ToArray();
        byte[] rebuiltCblc = BuildCblc(cblc, cbdt, glyphIds, map);
        byte[] rebuiltCbdt = BuildCbdt(cblc, cbdt, glyphIds);

        byte[] head = fontData.AsSpan(tables["head"].Offset, tables["head"].Length).ToArray();
        if (head.Length < 54)
            throw new InvalidDataException("The head table is truncated.");
        head[8] = head[9] = head[10] = head[11] = 0;
        WriteI16(head, 50, 0);

        byte[] hhea = fontData.AsSpan(tables["hhea"].Offset, tables["hhea"].Length).ToArray();
        if (hhea.Length < 36)
            throw new InvalidDataException("The hhea table is truncated.");
        WriteU16(hhea, 34, (ushort)glyphIds.Length);

        byte[] hmtx = BuildHmtx(fontData, tables, glyphIds);
        byte[] maxp = fontData.AsSpan(tables["maxp"].Offset, tables["maxp"].Length).ToArray();
        if (maxp.Length < 6)
            throw new InvalidDataException("The maxp table is truncated.");
        WriteU16(maxp, 4, (ushort)glyphIds.Length);

        var writer = new TtfWriter(TtfWriter.TrueTypeVersion);
        writer.AddTable("head", head);
        writer.AddTable("hhea", hhea);
        writer.AddTable("hmtx", hmtx);
        writer.AddTable("maxp", maxp);
        if (tables.TryGetValue("OS/2", out var os2))
            writer.AddTable("OS/2", fontData.AsSpan(os2.Offset, os2.Length).ToArray());
        if (tables.TryGetValue("name", out var name))
            writer.AddTable("name", fontData.AsSpan(name.Offset, name.Length).ToArray());
        if (tables.TryGetValue("post", out var post))
            writer.AddTable("post", fontData.AsSpan(post.Offset, post.Length).ToArray());
        if (tables.TryGetValue("cmap", out var cmap))
        {
            byte[] sourceCmap = fontData.AsSpan(cmap.Offset, cmap.Length).ToArray();
            writer.AddTable("cmap", includeUnicodeCmap
                ? UnicodeCmapBuilder.Build(sourceCmap, map)
                : BuildIdentityCmap(glyphIds));
        }
        writer.AddTable("CBLC", rebuiltCblc);
        writer.AddTable("CBDT", rebuiltCbdt);

        return (writer.Build(), map);
    }

    private readonly record struct TableEntry(int Offset, int Length);

    private static Dictionary<string, TableEntry> ReadTableDirectory(byte[] fontData)
    {
        if (fontData.Length < 12)
            throw new InvalidDataException("The font header is truncated.");
        ushort count = ReadU16(fontData, 4);
        if (count > 4096 || 12 + count * 16 > fontData.Length)
            throw new InvalidDataException("The sfnt table directory is truncated.");
        var tables = new Dictionary<string, TableEntry>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            int record = 12 + i * 16;
            string tag = System.Text.Encoding.ASCII.GetString(fontData, record, 4);
            uint offset = ReadU32(fontData, record + 8);
            uint length = ReadU32(fontData, record + 12);
            if (offset > fontData.Length || length > fontData.Length ||
                offset + (ulong)length > (ulong)fontData.Length)
                throw new InvalidDataException($"The {tag} table range is outside the font.");
            tables[tag] = new((int)offset, (int)length);
        }
        return tables;
    }

    private static int ReadGlyphCount(byte[] fontData, Dictionary<string, TableEntry> tables)
    {
        if (!tables.TryGetValue("maxp", out var maxp) || maxp.Length < 6)
            throw new InvalidDataException("The maxp table is truncated.");
        ushort count = ReadU16(fontData, maxp.Offset + 4);
        if (count == 0)
            throw new InvalidDataException("The bitmap font has no glyphs.");
        return count;
    }

    private static byte[] BuildHmtx(
        byte[] fontData,
        Dictionary<string, TableEntry> tables,
        ushort[] glyphIds)
    {
        if (!tables.TryGetValue("hhea", out var hheaEntry) ||
            !tables.TryGetValue("hmtx", out var hmtxEntry))
            throw new InvalidDataException("The bitmap font lacks horizontal metrics.");
        byte[] hhea = fontData.AsSpan(hheaEntry.Offset, hheaEntry.Length).ToArray();
        if (hhea.Length < 36)
            throw new InvalidDataException("The hhea table is truncated.");
        ushort sourceHMetrics = ReadU16(hhea, 34);
        int glyphCount = ReadGlyphCount(fontData, tables);
        if (sourceHMetrics == 0 || sourceHMetrics > glyphCount)
            throw new InvalidDataException("The horizontal metric count is out of range.");
        byte[] sourceHmtx = fontData.AsSpan(hmtxEntry.Offset, hmtxEntry.Length).ToArray();
        int sourceAdvanceOffset = sourceHMetrics * 4;
        ushort lastAdvance = sourceHMetrics == 0 ? (ushort)0 : ReadU16(sourceHmtx, 0);
        if (sourceAdvanceOffset > sourceHmtx.Length)
            throw new InvalidDataException("The hmtx table is truncated.");

        using var output = new MemoryStream();
        foreach (ushort glyph in glyphIds)
        {
            ushort advance;
            short bearing;
            if (glyph < sourceHMetrics)
            {
                int pos = glyph * 4;
                if (pos + 4 > sourceHmtx.Length)
                    throw new InvalidDataException("The hmtx table is truncated.");
                advance = ReadU16(sourceHmtx, pos);
                bearing = ReadI16(sourceHmtx, pos + 2);
            }
            else
            {
                if (sourceHMetrics > 0)
                    lastAdvance = ReadU16(sourceHmtx, (sourceHMetrics - 1) * 4);
                int pos = sourceAdvanceOffset + (glyph - sourceHMetrics) * 2;
                if (pos + 2 > sourceHmtx.Length)
                    throw new InvalidDataException("The hmtx table is truncated.");
                advance = lastAdvance;
                bearing = ReadI16(sourceHmtx, pos);
            }
            WriteU16(output, advance);
            WriteI16(output, bearing);
        }
        return output.ToArray();
    }

    private static byte[] BuildCblc(
        byte[] cblc,
        byte[] cbdt,
        ushort[] glyphIds,
        IReadOnlyDictionary<ushort, ushort> glyphIdMap)
    {
        if (cblc.Length < 8)
            throw new InvalidDataException("The CBLC table is truncated.");
        if (ReadU16(cblc, 0) != 3 || ReadU16(cblc, 2) != 0)
            throw new NotSupportedException("Only CBLC CBDT 3.0 bitmap tables are supported.");
        uint strikeCount = ReadU32(cblc, 4);
        if (strikeCount != 1)
            throw new NotSupportedException("Only one CBLC strike is supported.");
        if (cblc.Length < 56)
            throw new InvalidDataException("The CBLC strike header is truncated.");

        var retained = new SortedSet<ushort>(glyphIds.Where(g => g != 0));
        var records = new List<(ushort OldGlyph, ushort NewGlyph, byte[] MetricsAndImage)>();
        foreach (ushort oldGlyph in retained)
        {
            if (!glyphIdMap.TryGetValue(oldGlyph, out ushort newGlyph))
                continue;
            byte[]? data = FindFormat17Image(cblc, cbdt, oldGlyph);
            if (data is not null)
                records.Add((oldGlyph, newGlyph, data));
        }
        if (records.Count == 0)
            throw new NotSupportedException("No retained glyph has a supported format-17 CBDT image.");

        var sourceStrike = cblc.AsSpan(8, 48).ToArray();
        ushort first = records.Min(r => r.NewGlyph);
        ushort last = records.Max(r => r.NewGlyph);
        WriteU16(sourceStrike, 40, first);
        WriteU16(sourceStrike, 42, last);

        var cbdtPayload = new List<byte[]>();
        foreach (var record in records)
        {
            if (record.MetricsAndImage.Length < 9)
                throw new InvalidDataException("The CBDT format-17 record is truncated.");
            cbdtPayload.Add(record.MetricsAndImage);
        }

        var ranges = records
            .GroupBy(r => r.NewGlyph)
            .Select(g => g.Single())
            .OrderBy(r => r.NewGlyph)
            .ToArray();

        using var subtable = new MemoryStream();
        WriteU16(subtable, 1);
        WriteU16(subtable, 17);
        WriteU32(subtable, 4);
        for (int i = 0; i <= ranges.Length; i++)
        {
            int length = i == 0 ? 0 : ranges.Take(i).Sum(r => r.MetricsAndImage.Length);
            WriteU32(subtable, (uint)length);
        }

        using var indexArray = new MemoryStream();
        WriteU16(indexArray, first);
        WriteU16(indexArray, last);
        WriteU32(indexArray, 8);

        byte[] indexSubtable = subtable.ToArray();
        int arrayOffset = 56;
        int indexSize = 8 + indexSubtable.Length;
        WriteU32(sourceStrike, 0, (uint)arrayOffset);
        WriteU32(sourceStrike, 4, (uint)indexSize);
        WriteU32(sourceStrike, 8, 1);

        using var cblcOutput = new MemoryStream();
        WriteU16(cblcOutput, 3);
        WriteU16(cblcOutput, 0);
        WriteU32(cblcOutput, 1);
        cblcOutput.Write(sourceStrike);
        cblcOutput.Write(indexArray.ToArray());
        cblcOutput.Write(indexSubtable);
        return cblcOutput.ToArray();
    }

    private static byte[] BuildCbdt(
        byte[] cblc,
        byte[] cbdt,
        ushort[] glyphIds)
    {
        if (cbdt.Length < 4)
            throw new InvalidDataException("The CBDT table is truncated.");
        if (ReadU16(cbdt, 0) != 3 || ReadU16(cbdt, 2) != 0)
            throw new NotSupportedException("Only CBDT 3.0 is supported.");

        var retained = new SortedSet<ushort>(glyphIds.Where(g => g != 0));
        using var output = new MemoryStream();
        WriteU16(output, 3);
        WriteU16(output, 0);
        foreach (ushort oldGlyph in retained)
        {
            byte[]? data = FindFormat17Image(cblc, cbdt, oldGlyph);
            if (data is not null)
                output.Write(data);
        }
        return output.ToArray();
    }

    private static byte[]? FindFormat17Image(byte[] cblc, byte[] cbdt, ushort glyph)
    {
        if (cblc.Length < 56)
            throw new InvalidDataException("The CBLC strike header is truncated.");
        uint arrayOffset = ReadU32(cblc, 8);
        uint indexSize = ReadU32(cblc, 12);
        uint subtableCount = ReadU32(cblc, 16);
        if (arrayOffset + indexSize > cblc.Length || subtableCount == 0 || subtableCount > 65536)
            throw new InvalidDataException("Unsupported CBLC strike range.");

        uint arrayStart = arrayOffset;
        for (uint i = 0; i < subtableCount; i++)
        {
            uint record = arrayStart + i * 8;
            ushort first = ReadU16(cblc, (int)record);
            ushort last = ReadU16(cblc, (int)record + 2);
            uint extra = ReadU32(cblc, (int)record + 4);
            if (glyph < first || glyph > last)
                continue;
            uint subtable = arrayStart + extra;
            if (subtable + 8 > cblc.Length)
                throw new InvalidDataException("The CBLC index subtable is truncated.");
            ushort format = ReadU16(cblc, (int)subtable);
            ushort imageFormat = ReadU16(cblc, (int)subtable + 2);
            uint imageDataOffset = ReadU32(cblc, (int)subtable + 4);
            if (imageFormat != 17)
                throw new NotSupportedException("Only CBDT image format 17 is supported.");

            uint recordOffset = 0;
            uint recordLength = 0;
            if (format is 1 or 3)
            {
                uint count = (uint)(last - first + 1);
                uint offsetSize = format == 1 ? 4u : 2u;
                if (subtable + 8 + (count + 1) * offsetSize > cblc.Length)
                    throw new InvalidDataException("The CBLC offset array is truncated.");
                int indexInRange = glyph - first;
                uint previous = format == 1
                    ? ReadU32(cblc, (int)subtable + 8 + indexInRange * 4)
                    : ReadU16(cblc, (int)subtable + 8 + indexInRange * 2);
                uint next = format == 1
                    ? ReadU32(cblc, (int)subtable + 8 + (indexInRange + 1) * 4)
                    : ReadU16(cblc, (int)subtable + 8 + (indexInRange + 1) * 2);
                if (next < previous)
                    throw new InvalidDataException("CBLC offsets are out of order.");
                recordOffset = imageDataOffset + previous;
                recordLength = next - previous;
            }
            else if (format == 2)
            {
                if (subtable + 20 > cblc.Length)
                    throw new InvalidDataException("The CBLC format-2 subtable is truncated.");
                uint imageSize = ReadU32(cblc, (int)subtable + 8);
                if (imageSize == 0)
                    throw new InvalidDataException("CBLC format-2 image size is zero.");
                recordOffset = imageDataOffset + (uint)(glyph - first) * imageSize;
                recordLength = imageSize;
            }
            else if (format == 5)
            {
                if (subtable + 20 > cblc.Length)
                    throw new InvalidDataException("The CBLC format-5 subtable is truncated.");
                uint imageSize = ReadU32(cblc, (int)subtable + 8);
                uint glyphCount = ReadU32(cblc, (int)subtable + 20);
                if (imageSize == 0)
                    throw new InvalidDataException("CBLC format-5 image size is zero.");
                if (subtable + 24 + glyphCount * 2 > cblc.Length)
                    throw new InvalidDataException("The CBLC format-5 glyph array is truncated.");
                int glyphPosition = -1;
                ushort previousSparseGlyph = 0;
                for (uint j = 0; j < glyphCount; j++)
                {
                    ushort sparseGlyph = ReadU16(cblc, (int)subtable + 24 + (int)j * 2);
                    if (sparseGlyph == glyph)
                    {
                        glyphPosition = (int)j;
                        break;
                    }
                    if (j > 0)
                    {
                        if (sparseGlyph <= previousSparseGlyph)
                            throw new InvalidDataException("CBLC format-5 glyph IDs are not ordered.");
                    }
                    previousSparseGlyph = sparseGlyph;
                }
                if (glyphPosition < 0)
                    continue;
                recordOffset = imageDataOffset + (uint)glyphPosition * imageSize;
                recordLength = imageSize;
            }
            else if (format == 4)
            {
                if (subtable + 12 > cblc.Length)
                    throw new InvalidDataException("The CBLC format-4 subtable is truncated.");
                uint glyphCount = ReadU32(cblc, (int)subtable + 8);
                if (glyphCount > 65536 ||
                    subtable + 12 + (glyphCount + 1) * 4 > cblc.Length)
                    throw new InvalidDataException("The CBLC format-4 glyph-array is truncated.");

                ushort previousGlyph = 0;
                uint previousOffset = 0;
                bool found = false;
                for (uint j = 0; j < glyphCount; j++)
                {
                    uint pair = subtable + 12 + j * 4;
                    ushort sparseGlyph = ReadU16(cblc, (int)pair);
                    uint offset = ReadU16(cblc, (int)pair + 2);
                    if (j > 0 && sparseGlyph <= previousGlyph)
                        throw new InvalidDataException("CBLC format-4 glyph IDs are not ordered.");
                    if (j > 0 && offset < previousOffset)
                        throw new InvalidDataException("CBLC format-4 offsets are out of order.");
                    if (sparseGlyph == glyph)
                    {
                        uint nextPair = subtable + 12 + (j + 1) * 4;
                        if (nextPair + 4 > cblc.Length)
                            throw new InvalidDataException("The CBLC format-4 terminal offset is truncated.");
                        uint nextOffset = ReadU16(cblc, (int)nextPair + 2);
                        if (nextOffset < offset)
                            throw new InvalidDataException("CBLC format-4 offsets are out of order.");
                        recordOffset = imageDataOffset + offset;
                        recordLength = nextOffset - offset;
                        found = true;
                        break;
                    }
                    previousGlyph = sparseGlyph;
                    previousOffset = offset;
                }
                if (!found)
                    continue;
            }
            else
            {
                throw new NotSupportedException($"CBLC index format {format} is not supported.");
            }
            if (recordOffset + recordLength > cbdt.Length)
                throw new InvalidDataException("The CBDT glyph image is outside the table.");
            byte[] imageRecord = cbdt.AsSpan((int)recordOffset, (int)recordLength).ToArray();
            if (imageRecord.Length < 9)
                throw new InvalidDataException("The CBDT format-17 record is truncated.");
            uint dataLength = ReadU32(imageRecord, 5);
            if (dataLength > imageRecord.Length - 9)
                throw new InvalidDataException("The CBDT PNG payload is truncated.");
            return imageRecord;
        }
        return null;
    }

    private static byte[] BuildIdentityCmap(ushort[] glyphIds)
    {
        using var output = new MemoryStream();
        WriteU16(output, 12);
        WriteU16(output, 0);
        WriteU32(output, 16 + (uint)glyphIds.Length * 12);
        WriteU32(output, 0);
        WriteU32(output, (uint)glyphIds.Length);
        for (ushort i = 0; i < glyphIds.Length; i++)
        {
            WriteU32(output, i);
            WriteU32(output, i);
            WriteU32(output, i);
        }
        return output.ToArray();
    }

    private static ushort ReadU16(byte[] data, int offset)
    {
        if ((uint)offset + 2 > (uint)data.Length)
            throw new InvalidDataException("A bitmap table is truncated.");
        return BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));
    }

    private static short ReadI16(byte[] data, int offset)
    {
        if ((uint)offset + 2 > (uint)data.Length)
            throw new InvalidDataException("A horizontal metric table is truncated.");
        return BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(offset, 2));
    }

    private static uint ReadU32(byte[] data, int offset)
    {
        if ((uint)offset + 4 > (uint)data.Length)
            throw new InvalidDataException("A bitmap table is truncated.");
        return BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
    }

    private static void WriteU16(Stream output, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        output.Write(bytes);
    }

    private static void WriteI16(Stream output, short value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(bytes, value);
        output.Write(bytes);
    }

    private static void WriteU32(Stream output, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        output.Write(bytes);
    }

    private static void WriteU32(byte[] data, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset, 4), value);

    private static void WriteI16(byte[] data, int offset, short value) =>
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(offset, 2), value);

    private static void WriteU16(byte[] data, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset, 2), value);
}
