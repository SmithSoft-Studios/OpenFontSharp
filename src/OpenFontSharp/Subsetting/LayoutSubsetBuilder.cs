using System.Buffers.Binary;

namespace OpenFontSharp.Subsetting;

/// <summary>Builds the supported subset of OpenType GSUB ligature substitutions.</summary>
internal static class LayoutSubsetBuilder
{
    private const uint LigaTag = 0x6C696761;
    private const uint CligTag = 0x636C6967;

    internal static byte[] BuildGsub(byte[] gsub, IReadOnlyDictionary<ushort, ushort> glyphIdMap)
    {
        ArgumentNullException.ThrowIfNull(gsub);
        ArgumentNullException.ThrowIfNull(glyphIdMap);
        if (gsub.Length < 10)
            throw new InvalidDataException("The GSUB table header is truncated.");

        ushort major = ReadU16(gsub, 0);
        ushort minor = ReadU16(gsub, 2);
        if (major != 1)
            throw new InvalidDataException("Unsupported GSUB major version.");
        ushort featureOffset = ReadU16(gsub, 6);
        ushort lookupOffset = ReadU16(gsub, 8);
        if (featureOffset == 0 || lookupOffset == 0)
            return [];

        var ligaLookupIndices = ReadFeatureLookupIndices(gsub, featureOffset, [LigaTag, CligTag]);
        if (ligaLookupIndices.Count == 0)
            return [];

        var lookupOffsets = ReadLookupOffsets(gsub, lookupOffset);
        var subtableBytes = new List<byte[]>();
        foreach (ushort lookupIndex in ligaLookupIndices)
        {
            if (lookupIndex >= lookupOffsets.Count)
                continue;
            int lookupStart = lookupOffset + lookupOffsets[lookupIndex];
            if (lookupStart + 6 > gsub.Length)
                throw new InvalidDataException("A GSUB lookup is truncated.");

            ushort lookupType = ReadU16(gsub, lookupStart);
            if (lookupType != 4)
                continue;
            ushort subTableCount = ReadU16(gsub, lookupStart + 4);
            if (subTableCount == 0)
                continue;

            for (ushort i = 0; i < subTableCount; i++)
            {
                int offsetPos = lookupStart + 6 + i * 2;
                if (offsetPos + 2 > gsub.Length)
                    throw new InvalidDataException("A GSUB lookup offset array is truncated.");
                int subTableStart = lookupStart + ReadU16(gsub, offsetPos);
                byte[]? rebuilt = BuildLigatureSubtable(gsub, subTableStart, glyphIdMap);
                if (rebuilt is not null)
                    subtableBytes.Add(rebuilt);
            }
        }
        if (subtableBytes.Count == 0)
            return [];

        byte[] scriptList = BuildScriptList();
        byte[] lookupList = BuildLookupList(subtableBytes);
        byte[] featureList = BuildFeatureList(subtableBytes.Count);

        using var output = new MemoryStream();
        WriteU16(output, 1);
        WriteU16(output, minor);
        ushort headerSize = minor == 1 ? (ushort)14 : (ushort)10;
        WriteU16(output, headerSize);
        WriteU16(output, checked((ushort)(headerSize + scriptList.Length)));
        WriteU16(output, checked((ushort)(headerSize + scriptList.Length + featureList.Length)));
        if (minor == 1)
            WriteU32(output, 0);
        output.Write(scriptList);
        output.Write(featureList);
        output.Write(lookupList);
        return output.ToArray();
    }

    private static byte[] BuildLigatureSubtable(
        byte[] gsub,
        int start,
        IReadOnlyDictionary<ushort, ushort> glyphIdMap)
    {
        if (start + 6 > gsub.Length)
            throw new InvalidDataException("A GSUB ligature subtable is truncated.");
        if (ReadU16(gsub, start) != 1)
            return null!;
        ushort coverageOffset = ReadU16(gsub, start + 2);
        ushort ligatureSetCount = ReadU16(gsub, start + 4);
        if (coverageOffset == 0 || ligatureSetCount == 0)
            return null!;
        if (start + 6 + ligatureSetCount * 2 > gsub.Length)
            throw new InvalidDataException("A GSUB ligature-set offset array is truncated.");

        ushort[] coverage = ReadCoverage(gsub, start + coverageOffset);
        if (coverage.Length != ligatureSetCount)
            return null!;

        var coverageGlyphs = new List<ushort>();
        var ligatureSets = new List<byte[]>();
        for (ushort i = 0; i < ligatureSetCount; i++)
        {
            ushort firstGlyph = coverage[i];
            if (!glyphIdMap.TryGetValue(firstGlyph, out ushort newFirstGlyph))
                continue;

            ushort ligatureSetOffset = ReadU16(gsub, start + 6 + i * 2);
            int ligatureSetStart = start + ligatureSetOffset;
            if (ligatureSetStart + 2 > gsub.Length)
                throw new InvalidDataException("A GSUB ligature set is truncated.");
            ushort ligatureCount = ReadU16(gsub, ligatureSetStart);
            if (ligatureSetStart + 2 + ligatureCount * 2 > gsub.Length)
                throw new InvalidDataException("A GSUB ligature offset array is truncated.");

            var ligatures = new List<byte[]>();
            for (ushort j = 0; j < ligatureCount; j++)
            {
                ushort ligatureOffset = ReadU16(gsub, ligatureSetStart + 2 + j * 2);
                int ligatureStart = ligatureSetStart + ligatureOffset;
                if (ligatureStart + 4 > gsub.Length)
                    throw new InvalidDataException("A GSUB ligature record is truncated.");
                ushort ligGlyph = ReadU16(gsub, ligatureStart);
                ushort componentCount = ReadU16(gsub, ligatureStart + 2);
                if (ligatureStart + 4 + (componentCount - 1) * 2 > gsub.Length)
                    throw new InvalidDataException("A GSUB ligature component array is truncated.");
                if (componentCount < 2)
                    continue;

                bool retained = glyphIdMap.TryGetValue(ligGlyph, out ushort newLigGlyph);
                if (!retained)
                    continue;
                var components = new ushort[componentCount - 1];
                for (int k = 0; k < components.Length; k++)
                {
                    ushort component = ReadU16(gsub, ligatureStart + 4 + k * 2);
                    if (!glyphIdMap.TryGetValue(component, out ushort newComponent))
                    {
                        retained = false;
                        break;
                    }
                    components[k] = newComponent;
                }
                if (!retained)
                    continue;

                using var ligature = new MemoryStream();
                WriteU16(ligature, newLigGlyph);
                WriteU16(ligature, componentCount);
                foreach (ushort component in components)
                    WriteU16(ligature, component);
                ligatures.Add(ligature.ToArray());
            }
            if (ligatures.Count == 0)
                continue;

            coverageGlyphs.Add(newFirstGlyph);
            ligatureSets.Add(BuildLigatureSet(ligatures));
        }
        if (ligatureSets.Count == 0)
            return null!;

        ushort[] coverageArray = coverageGlyphs.ToArray();
        return BuildLigatureSubtable(coverageArray, ligatureSets);
    }

    private static byte[] BuildLigatureSet(IReadOnlyList<byte[]> ligatures)
    {
        using var output = new MemoryStream();
        WriteU16(output, checked((ushort)ligatures.Count));
        ushort offset = checked((ushort)(2 + ligatures.Count * 2));
        foreach (byte[] ligature in ligatures)
        {
            WriteU16(output, offset);
            offset = checked((ushort)(offset + ligature.Length));
        }
        foreach (byte[] ligature in ligatures)
            output.Write(ligature);
        return output.ToArray();
    }

    private static byte[] BuildLigatureSubtable(ushort[] coverage, IReadOnlyList<byte[]> ligatureSets)
    {
        using var output = new MemoryStream();
        WriteU16(output, 1);
        ushort coverageOffset = checked((ushort)(6 + ligatureSets.Count * 2));
        WriteU16(output, coverageOffset);
        WriteU16(output, checked((ushort)ligatureSets.Count));

        ushort ligatureSetOffset = checked((ushort)(coverageOffset + 4 + coverage.Length * 2));
        foreach (byte[] ligatureSet in ligatureSets)
        {
            WriteU16(output, ligatureSetOffset);
            ligatureSetOffset = checked((ushort)(ligatureSetOffset + ligatureSet.Length));
        }

        WriteU16(output, 1);
        WriteU16(output, checked((ushort)coverage.Length));
        foreach (ushort glyph in coverage)
            WriteU16(output, glyph);

        foreach (byte[] ligatureSet in ligatureSets)
            output.Write(ligatureSet);
        return output.ToArray();
    }

    private static byte[] BuildScriptList()
    {
        using var output = new MemoryStream();
        WriteU16(output, 0);
        return output.ToArray();
    }

    private static byte[] BuildFeatureList(int lookupCount)
    {
        using var output = new MemoryStream();
        WriteU16(output, 1);
        output.Write("liga"u8);
        WriteU16(output, 8);
        WriteU16(output, 0);
        WriteU16(output, checked((ushort)lookupCount));
        for (ushort i = 0; i < lookupCount; i++)
            WriteU16(output, i);
        return output.ToArray();
    }

    private static byte[] BuildLookupList(IReadOnlyList<byte[]> subtableBytes)
    {
        using var output = new MemoryStream();
        WriteU16(output, checked((ushort)subtableBytes.Count));
        ushort lookupOffset = checked((ushort)(2 + subtableBytes.Count * 2));
        for (int i = 0; i < subtableBytes.Count; i++)
        {
            WriteU16(output, lookupOffset);
            lookupOffset = checked((ushort)(lookupOffset + 8 + subtableBytes[i].Length));
        }
        foreach (byte[] subtable in subtableBytes)
        {
            WriteU16(output, 4);
            WriteU16(output, 0);
            WriteU16(output, 1);
            WriteU16(output, 8);
            output.Write(subtable);
        }
        return output.ToArray();
    }

    private static HashSet<ushort> ReadFeatureLookupIndices(byte[] gsub, int featureOffset, IReadOnlyList<uint> tags)
    {
        if (featureOffset + 2 > gsub.Length)
            throw new InvalidDataException("A GSUB FeatureList is truncated.");
        ushort featureCount = ReadU16(gsub, featureOffset);
        if (featureOffset + 2 + featureCount * 6 > gsub.Length)
            throw new InvalidDataException("A GSUB FeatureRecord array is truncated.");

        var result = new HashSet<ushort>();
        var tagSet = new HashSet<uint>(tags);
        for (ushort i = 0; i < featureCount; i++)
        {
            int record = featureOffset + 2 + i * 6;
            uint tag = ReadU32(gsub, record);
            if (!tagSet.Contains(tag))
                continue;
            ushort featureTableOffset = ReadU16(gsub, record + 4);
            int featureTable = featureOffset + featureTableOffset;
            if (featureTable + 4 > gsub.Length)
                throw new InvalidDataException("A GSUB Feature table is truncated.");
            ushort lookupCount = ReadU16(gsub, featureTable + 2);
            if (featureTable + 4 + lookupCount * 2 > gsub.Length)
                throw new InvalidDataException("A GSUB Feature lookup array is truncated.");
            for (ushort j = 0; j < lookupCount; j++)
                result.Add(ReadU16(gsub, featureTable + 4 + j * 2));
        }
        return result;
    }

    private static List<ushort> ReadLookupOffsets(byte[] gsub, int lookupOffset)
    {
        if (lookupOffset + 2 > gsub.Length)
            throw new InvalidDataException("A GSUB LookupList is truncated.");
        ushort count = ReadU16(gsub, lookupOffset);
        if (lookupOffset + 2 + count * 2 > gsub.Length)
            throw new InvalidDataException("A GSUB LookupList offset array is truncated.");
        var offsets = new List<ushort>(count);
        for (ushort i = 0; i < count; i++)
            offsets.Add(ReadU16(gsub, lookupOffset + 2 + i * 2));
        return offsets;
    }

    private static ushort[] ReadCoverage(byte[] gsub, int start)
    {
        if (start + 4 > gsub.Length)
            throw new InvalidDataException("A GSUB Coverage table is truncated.");
        ushort format = ReadU16(gsub, start);
        if (format == 1)
        {
            ushort count = ReadU16(gsub, start + 2);
            if (start + 4 + count * 2 > gsub.Length)
                throw new InvalidDataException("A GSUB Coverage format 1 table is truncated.");
            var glyphs = new ushort[count];
            for (ushort i = 0; i < count; i++)
                glyphs[i] = ReadU16(gsub, start + 4 + i * 2);
            return glyphs;
        }
        if (format == 2)
        {
            ushort rangeCount = ReadU16(gsub, start + 2);
            if (start + 4 + rangeCount * 6 > gsub.Length)
                throw new InvalidDataException("A GSUB Coverage format 2 table is truncated.");
            var glyphs = new List<ushort>();
            for (ushort i = 0; i < rangeCount; i++)
            {
                int range = start + 4 + i * 6;
                ushort startGlyph = ReadU16(gsub, range);
                ushort endGlyph = ReadU16(gsub, range + 2);
                if (endGlyph < startGlyph)
                    throw new InvalidDataException("A GSUB Coverage range is reversed.");
                for (int glyph = startGlyph; glyph <= endGlyph; glyph++)
                    glyphs.Add((ushort)glyph);
            }
            return glyphs.ToArray();
        }
        throw new InvalidDataException("Unsupported GSUB Coverage format.");
    }

    private static ushort ReadU16(byte[] data, int offset)
    {
        if ((uint)offset + 2 > (uint)data.Length)
            throw new InvalidDataException("The GSUB data is truncated.");
        return BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));
    }

    private static uint ReadU32(byte[] data, int offset)
    {
        if ((uint)offset + 4 > (uint)data.Length)
            throw new InvalidDataException("The GSUB data is truncated.");
        return BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
    }

    private static void WriteU16(Stream output, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        output.Write(bytes);
    }

    private static void WriteU32(Stream output, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        output.Write(bytes);
    }
}
