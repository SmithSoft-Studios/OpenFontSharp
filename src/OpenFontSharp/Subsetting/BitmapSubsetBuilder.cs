using System.Buffers.Binary;

namespace OpenFontSharp.Subsetting;

/// <summary>Builds the subset form for CBLC/CBDT and EBLC/EBDT bitmap-only fonts.</summary>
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

        TableEntry locationEntry = default;
        TableEntry dataEntry = default;
        bool isEblc = tables.TryGetValue("EBLC", out locationEntry) &&
                      tables.TryGetValue("EBDT", out dataEntry);
        if (!isEblc &&
            (!tables.TryGetValue("CBLC", out locationEntry) ||
             !tables.TryGetValue("CBDT", out dataEntry)))
            throw new NotSupportedException("A bitmap subset requires CBLC/CBDT or EBLC/EBDT tables.");
        if (!tables.TryGetValue("head", out _) ||
            !tables.TryGetValue("hhea", out _) ||
            !tables.TryGetValue("hmtx", out _) ||
            !tables.TryGetValue("maxp", out _))
            throw new InvalidDataException("The bitmap font lacks required metrics tables.");

        byte[] rebuiltLocation;
        byte[] rebuiltData;
        string locationTag;
        string dataTag;
        if (isEblc)
        {
            byte[] eblc = fontData.AsSpan(locationEntry.Offset, locationEntry.Length).ToArray();
            byte[] ebdt = fontData.AsSpan(dataEntry.Offset, dataEntry.Length).ToArray();
            rebuiltLocation = BuildEblc(eblc, ebdt, glyphIds, map);
            rebuiltData = BuildEbdt(eblc, ebdt, glyphIds);
            locationTag = "EBLC";
            dataTag = "EBDT";
        }
        else
        {
            byte[] cblc = fontData.AsSpan(locationEntry.Offset, locationEntry.Length).ToArray();
            byte[] cbdt = fontData.AsSpan(dataEntry.Offset, dataEntry.Length).ToArray();
            rebuiltLocation = BuildCblc(cblc, cbdt, glyphIds, map);
            rebuiltData = BuildCbdt(cblc, cbdt, glyphIds);
            locationTag = "CBLC";
            dataTag = "CBDT";
        }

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
        writer.AddTable(locationTag, rebuiltLocation);
        writer.AddTable(dataTag, rebuiltData);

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
        var records = new List<(ushort OldGlyph, ushort NewGlyph, ushort ImageFormat, byte[]? SharedMetrics, byte[] MetricsAndImage)>();
        foreach (ushort oldGlyph in retained)
        {
            if (!glyphIdMap.TryGetValue(oldGlyph, out ushort newGlyph))
                continue;
            byte[]? data = FindPngImage(cblc, cbdt, oldGlyph, out ushort imageFormat, out byte[]? sharedMetrics);
            if (data is not null)
                records.Add((oldGlyph, newGlyph, imageFormat, sharedMetrics, data));
        }
        if (records.Count == 0)
            throw new NotSupportedException("No retained glyph has a supported CBDT image format 17, 18 or 19.");
        ushort retainedImageFormat = records[0].ImageFormat;
        if (records.Any(r => r.ImageFormat != retainedImageFormat))
            throw new NotSupportedException("Mixed CBDT PNG image formats are not supported.");

        var sourceStrike = cblc.AsSpan(8, 48).ToArray();
        ushort first = records.Min(r => r.NewGlyph);
        ushort last = records.Max(r => r.NewGlyph);
        WriteU16(sourceStrike, 40, first);
        WriteU16(sourceStrike, 42, last);

        var cbdtPayload = new List<byte[]>();
        foreach (var record in records)
        {
            int minimumLength = retainedImageFormat == 18 ? 12 : retainedImageFormat == 19 ? 4 : 9;
            if (record.MetricsAndImage.Length < minimumLength)
                throw new InvalidDataException($"The CBDT format-{retainedImageFormat} record is truncated.");
            cbdtPayload.Add(record.MetricsAndImage);
        }

        var ranges = records
            .GroupBy(r => r.NewGlyph)
            .Select(g => g.Single())
            .OrderBy(r => r.NewGlyph)
            .ToArray();

        using var subtable = new MemoryStream();
        if (retainedImageFormat == 19)
        {
            byte[]? sharedMetrics = records[0].SharedMetrics ??
                throw new InvalidDataException("CBDT format-19 requires shared index metrics.");
            if (records.Any(r => r.SharedMetrics is null ||
                !r.SharedMetrics.AsSpan().SequenceEqual(sharedMetrics)))
                throw new InvalidDataException("Inconsistent shared metrics in CBDT format-19 ranges.");
            uint imageSize = checked((uint)records[0].MetricsAndImage.Length);
            if (records.Any(r => r.MetricsAndImage.Length != (int)imageSize))
                throw new InvalidDataException("Inconsistent CBDT format-19 image sizes.");
            WriteU16(subtable, 5);
            WriteU16(subtable, 19);
            WriteU32(subtable, 4);
            WriteU32(subtable, imageSize);
            subtable.Write(sharedMetrics);
            WriteU32(subtable, checked((uint)ranges.Length));
            foreach (var range in ranges)
                WriteU16(subtable, range.NewGlyph);
        }
        else
        {
            WriteU16(subtable, 1);
            WriteU16(subtable, retainedImageFormat);
            WriteU32(subtable, 4);
            for (int i = 0; i <= ranges.Length; i++)
            {
                int length = i == 0 ? 0 : ranges.Take(i).Sum(r => r.MetricsAndImage.Length);
                WriteU32(subtable, (uint)length);
            }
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
            byte[]? data = FindPngImage(cblc, cbdt, oldGlyph, out _, out _);
            if (data is not null)
                output.Write(data);
        }
        return output.ToArray();
    }

    private static byte[]? FindPngImage(
        byte[] cblc,
        byte[] cbdt,
        ushort glyph,
        out ushort imageFormat,
        out byte[]? sharedMetrics)
    {
        imageFormat = 0;
        sharedMetrics = null;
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
            ushort sourceImageFormat = ReadU16(cblc, (int)subtable + 2);
            uint imageDataOffset = ReadU32(cblc, (int)subtable + 4);
            if (sourceImageFormat is not (17 or 18 or 19))
                throw new NotSupportedException("Only CBDT image formats 17, 18 and 19 are supported.");
            imageFormat = sourceImageFormat;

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
                if (sourceImageFormat == 19)
                    sharedMetrics = cblc.AsSpan((int)subtable + 12, 8).ToArray();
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
                if (sourceImageFormat == 19)
                    sharedMetrics = cblc.AsSpan((int)subtable + 12, 8).ToArray();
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
            int metricsLength = sourceImageFormat switch
            {
                17 => 5,
                18 => 8,
                19 => 0,
                _ => throw new InvalidDataException("Unsupported CBDT PNG image format.")
            };
            int lengthFieldOffset = metricsLength;
            if (imageRecord.Length < lengthFieldOffset + 4)
                throw new InvalidDataException($"The CBDT format-{sourceImageFormat} record is truncated.");
            uint dataLength = ReadU32(imageRecord, lengthFieldOffset);
            if (dataLength > imageRecord.Length - lengthFieldOffset - 4)
                throw new InvalidDataException("The CBDT PNG payload is truncated.");
            return imageRecord;
        }
        return null;
    }

    private readonly record struct EbdtImage(
        ushort OldGlyph,
        ushort NewGlyph,
        ushort ImageFormat,
        ushort IndexFormat,
        byte[] Payload,
        byte[]? SharedMetrics,
        uint ImageSize);

    private static byte[] BuildEblc(
        byte[] eblc,
        byte[] ebdt,
        ushort[] glyphIds,
        IReadOnlyDictionary<ushort, ushort> glyphIdMap)
    {
        if (eblc.Length < 56)
            throw new InvalidDataException("The EBLC strike header is truncated.");
        if (ReadU16(eblc, 0) != 2 || ReadU16(eblc, 2) != 0)
            throw new NotSupportedException("Only EBLC 2.0 bitmap tables are supported.");
        uint strikeCount = ReadU32(eblc, 4);
        if (strikeCount != 1)
            throw new NotSupportedException("Only one EBLC strike is supported.");

        var retained = new SortedSet<ushort>(glyphIds.Where(g => g != 0));
        var records = new List<EbdtImage>();
        foreach (ushort oldGlyph in retained)
        {
            if (!glyphIdMap.TryGetValue(oldGlyph, out ushort newGlyph))
                continue;
            EbdtImage? image = FindEbdtImage(eblc, ebdt, oldGlyph, newGlyph);
            if (image is not null)
                records.Add(image.Value);
        }
        if (records.Count == 0)
            throw new NotSupportedException("No retained glyph has a supported format-1 or format-5 EBDT image.");

        if (records.Any(r => r.ImageFormat is not (1 or 5)))
            throw new NotSupportedException("Only EBDT image formats 1 and 5 are supported.");
        bool hasFormat1 = records.Any(r => r.ImageFormat == 1);
        bool hasFormat5 = records.Any(r => r.ImageFormat == 5);
        if (hasFormat1 && hasFormat5)
            throw new NotSupportedException("Mixed EBDT image formats 1 and 5 are not supported.");

        var sourceStrike = eblc.AsSpan(8, 48).ToArray();
        ushort first = records.Min(r => r.NewGlyph);
        ushort last = records.Max(r => r.NewGlyph);
        WriteU16(sourceStrike, 40, first);
        WriteU16(sourceStrike, 42, last);

        byte[] indexArray;
        byte[] subtable;
        if (hasFormat1)
        {
            ushort format1First = records.Min(r => r.NewGlyph);
            ushort format1Last = records.Max(r => r.NewGlyph);
            var payloads = new Dictionary<ushort, byte[]>();
            foreach (var record in records)
                payloads[record.NewGlyph] = record.Payload;

            using var format1Subtable = new MemoryStream();
            WriteU16(format1Subtable, 1);
            WriteU16(format1Subtable, 1);
            WriteU32(format1Subtable, 4);
            uint offset = 0;
            for (int i = format1First; i <= format1Last; i++)
            {
                ushort glyph = checked((ushort)i);
                WriteU32(format1Subtable, offset);
                if (payloads.TryGetValue(glyph, out byte[]? payload))
                    offset = checked((uint)(offset + payload.Length));
            }
            WriteU32(format1Subtable, offset);
            subtable = format1Subtable.ToArray();
            indexArray = BuildIndexArray(format1First, format1Last, 8);
        }
        else
        {
            var firstRecord = records[0];
            byte[] sharedMetrics = firstRecord.SharedMetrics ??
                throw new InvalidDataException("EBDT format 5 requires shared BigGlyphMetrics.");
            if (records.Any(r => r.SharedMetrics is null ||
                !r.SharedMetrics.AsSpan().SequenceEqual(sharedMetrics)))
                throw new InvalidDataException("Inconsistent shared metrics in EBDT format-5 ranges.");

            var sparse = records
                .OrderBy(r => r.NewGlyph)
                .ToArray();
            uint imageSize = firstRecord.ImageSize;
            if (imageSize == 0)
                throw new InvalidDataException("EBDT format-5 image size is zero.");
            if (sparse.Any(r => r.ImageSize != imageSize))
                throw new InvalidDataException("Inconsistent image sizes in EBDT format-5 ranges.");

            using var format5Subtable = new MemoryStream();
            WriteU16(format5Subtable, 5);
            WriteU16(format5Subtable, 5);
            WriteU32(format5Subtable, 4);
            WriteU32(format5Subtable, imageSize);
            format5Subtable.Write(sharedMetrics);
            WriteU32(format5Subtable, checked((uint)sparse.Length));
            foreach (var record in sparse)
                WriteU16(format5Subtable, record.NewGlyph);
            subtable = format5Subtable.ToArray();
            indexArray = BuildIndexArray(sparse[0].NewGlyph, sparse[^1].NewGlyph, 8);
        }

        using var cblcOutput = new MemoryStream();
        WriteU16(cblcOutput, 2);
        WriteU16(cblcOutput, 0);
        WriteU32(cblcOutput, 1);
        cblcOutput.Write(sourceStrike);

        int subtableArrayOffset = 56;
        int subtableArrayLength = 8 + subtable.Length;
        WriteU32(sourceStrike, 0, (uint)subtableArrayOffset);
        WriteU32(sourceStrike, 4, (uint)subtableArrayLength);
        WriteU32(sourceStrike, 8, 1);

        cblcOutput.SetLength(0);
        WriteU16(cblcOutput, 2);
        WriteU16(cblcOutput, 0);
        WriteU32(cblcOutput, 1);
        cblcOutput.Write(sourceStrike);
        cblcOutput.Write(indexArray);
        cblcOutput.Write(subtable);
        return cblcOutput.ToArray();
    }

    private static byte[] BuildIndexArray(ushort first, ushort last, uint extra)
    {
        using var output = new MemoryStream();
        WriteU16(output, first);
        WriteU16(output, last);
        WriteU32(output, extra);
        return output.ToArray();
    }

    private static byte[] BuildEbdt(
        byte[] eblc,
        byte[] ebdt,
        ushort[] glyphIds)
    {
        if (ebdt.Length < 4)
            throw new InvalidDataException("The EBDT table is truncated.");
        if (ReadU16(ebdt, 0) != 2 || ReadU16(ebdt, 2) != 0)
            throw new NotSupportedException("Only EBDT 2.0 is supported.");

        var retained = new SortedSet<ushort>(glyphIds.Where(g => g != 0));
        using var output = new MemoryStream();
        WriteU16(output, 2);
        WriteU16(output, 0);
        foreach (ushort oldGlyph in retained)
        {
            EbdtImage? image = FindEbdtImage(eblc, ebdt, oldGlyph, oldGlyph);
            if (image is not null)
                output.Write(image.Value.Payload);
        }
        return output.ToArray();
    }

    private static EbdtImage? FindEbdtImage(
        byte[] eblc,
        byte[] ebdt,
        ushort oldGlyph,
        ushort newGlyph)
    {
        if (eblc.Length < 56)
            throw new InvalidDataException("The EBLC strike header is truncated.");
        uint arrayOffset = ReadU32(eblc, 8);
        uint indexSize = ReadU32(eblc, 12);
        uint subtableCount = ReadU32(eblc, 16);
        if ((ulong)arrayOffset + indexSize > (ulong)eblc.Length || subtableCount == 0 || subtableCount > 65536)
            throw new InvalidDataException("Unsupported EBLC strike range.");

        for (uint i = 0; i < subtableCount; i++)
        {
            ulong record = (ulong)arrayOffset + (ulong)i * 8;
            if (record + 8 > (ulong)eblc.Length)
                throw new InvalidDataException("The EBLC index subtable array is truncated.");
            ushort first = ReadU16(eblc, (int)record);
            ushort last = ReadU16(eblc, (int)record + 2);
            uint offset = ReadU32(eblc, (int)record + 4);
            if (oldGlyph < first || oldGlyph > last)
                continue;
            uint subtable = arrayOffset + offset;
            if ((ulong)subtable + 8 > (ulong)eblc.Length)
                throw new InvalidDataException("The EBLC index subtable is truncated.");

            ushort format = ReadU16(eblc, (int)subtable);
            ushort imageFormat = ReadU16(eblc, (int)subtable + 2);
            uint imageDataOffset = ReadU32(eblc, (int)subtable + 4);
            if (imageFormat is not (1 or 5))
                throw new NotSupportedException("Only EBDT image formats 1 and 5 are supported.");

            if (format == 1)
            {
                if (imageFormat != 1)
                    throw new NotSupportedException("EBLC index format 1 requires EBDT image format 1.");
                uint count = (uint)(last - first + 1);
                if ((ulong)subtable + 8 + (ulong)(count + 1) * 4 > (ulong)eblc.Length)
                    throw new InvalidDataException("The EBLC format-1 offset array is truncated.");
                int index = oldGlyph - first;
                uint previous = ReadU32(eblc, (int)subtable + 8 + index * 4);
                uint next = ReadU32(eblc, (int)subtable + 8 + (index + 1) * 4);
                if (next < previous)
                    throw new InvalidDataException("EBLC format-1 offsets are out of order.");
                ulong format1RecordOffset = (ulong)imageDataOffset + previous;
                uint recordLength = next - previous;
                if (recordLength == 0)
                    continue;
                if (format1RecordOffset + recordLength > (ulong)ebdt.Length ||
                    format1RecordOffset > uint.MaxValue)
                    throw new InvalidDataException("The EBDT glyph image is outside the table.");
                byte[] payload = ebdt.AsSpan((int)format1RecordOffset, (int)recordLength).ToArray();
                if (payload.Length < 5)
                    throw new InvalidDataException("The EBDT format-1 glyph image is truncated.");
                return new EbdtImage(oldGlyph, newGlyph, imageFormat, format, payload, null, recordLength);
            }
            if (format is 2 or 5)
            {
                if (imageFormat != 5)
                    throw new NotSupportedException("EBLC index formats 2 and 5 require EBDT image format 5.");
                if ((ulong)subtable + 20 > (ulong)eblc.Length)
                    throw new InvalidDataException("The EBLC format-2/5 subtable is truncated.");
                uint imageSize = ReadU32(eblc, (int)subtable + 8);
                byte[] sharedMetrics = eblc.AsSpan((int)subtable + 12, 8).ToArray();
                if (imageSize == 0)
                    throw new InvalidDataException("EBLC format-2/5 image size is zero.");

                uint count = format == 5
                    ? ReadU32(eblc, (int)subtable + 20)
                    : (uint)(last - first + 1);
                if (format == 5)
                {
                    if (count > 65536 ||
                        (ulong)subtable + 24 + (ulong)count * 2 > (ulong)eblc.Length)
                        throw new InvalidDataException("The EBLC format-5 glyph array is truncated.");
                    bool found = false;
                    uint position = 0;
                    for (uint j = 0; j < count; j++)
                    {
                        ushort sparseGlyph = ReadU16(eblc, (int)subtable + 24 + (int)j * 2);
                        if (j > 0)
                        {
                            ushort previous = ReadU16(eblc, (int)subtable + 24 + (int)(j - 1) * 2);
                            if (sparseGlyph <= previous)
                                throw new InvalidDataException("EBLC format-5 glyph IDs are not ordered.");
                        }
                        if (sparseGlyph == oldGlyph)
                        {
                            found = true;
                            position = j;
                        }
                    }
                    if (!found)
                        continue;
                    ulong sparseRecordOffset = (ulong)imageDataOffset + (ulong)position * imageSize;
                    if (sparseRecordOffset + imageSize > (ulong)ebdt.Length ||
                        sparseRecordOffset > uint.MaxValue)
                        throw new InvalidDataException("The EBDT format-5 glyph image is outside the table.");
                    byte[] payload = ebdt.AsSpan((int)sparseRecordOffset, (int)imageSize).ToArray();
                    return new EbdtImage(oldGlyph, newGlyph, imageFormat, format, payload, sharedMetrics, imageSize);
                }

                if (oldGlyph < first)
                    continue;
                uint format2Position = (uint)(oldGlyph - first);
                ulong format2RecordOffset = (ulong)imageDataOffset + (ulong)format2Position * imageSize;
                if (format2RecordOffset + imageSize > (ulong)ebdt.Length ||
                    format2RecordOffset > uint.MaxValue)
                    throw new InvalidDataException("The EBDT format-5 glyph image is outside the table.");
                byte[] format2Payload = ebdt.AsSpan((int)format2RecordOffset, (int)imageSize).ToArray();
                return new EbdtImage(oldGlyph, newGlyph, imageFormat, format, format2Payload, sharedMetrics, imageSize);
            }
            throw new NotSupportedException($"EBLC index format {format} is not supported.");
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
