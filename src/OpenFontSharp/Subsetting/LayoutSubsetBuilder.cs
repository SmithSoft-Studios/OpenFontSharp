using System.Buffers.Binary;

namespace OpenFontSharp.Subsetting;

/// <summary>Builds the supported subset of OpenType GSUB ligature substitutions.</summary>
internal static class LayoutSubsetBuilder
{
    private const uint LigaTag = 0x6C696761;
    private const uint CligTag = 0x636C6967;

    internal static byte[] BuildGdef(byte[] gdef, IReadOnlyDictionary<ushort, ushort> glyphIdMap)
    {
        ArgumentNullException.ThrowIfNull(gdef);
        ArgumentNullException.ThrowIfNull(glyphIdMap);
        if (gdef.Length < 12)
            throw new InvalidDataException("The GDEF table header is truncated.");

        ushort major = ReadU16(gdef, 0);
        ushort minor = ReadU16(gdef, 2);
        if (major != 1)
            throw new InvalidDataException("Unsupported GDEF major version.");

        int headerSize = minor switch
        {
            0 => 12,
            2 => 14,
            3 => 18,
            _ => throw new InvalidDataException("Unsupported GDEF minor version.")
        };
        if (gdef.Length < headerSize)
            throw new InvalidDataException("The GDEF table header is truncated.");

        ushort glyphClassOffset = ReadU16(gdef, 4);
        if (glyphClassOffset == 0)
            return [];
        if (glyphClassOffset >= gdef.Length)
            throw new InvalidDataException("The GDEF GlyphClassDef offset is out of range.");

        int classStart = glyphClassOffset;
        if (classStart + 4 > gdef.Length)
            throw new InvalidDataException("The GDEF GlyphClassDef table is truncated.");
        ushort format = ReadU16(gdef, classStart);
        if (format == 1)
            return BuildGdefFormat1(gdef, classStart, glyphIdMap);
        if (format == 2)
            return BuildGdefFormat2(gdef, classStart, glyphIdMap);
        throw new InvalidDataException("Unsupported GDEF GlyphClassDef format.");
    }

    private static byte[] BuildGdefFormat1(
        byte[] gdef,
        int classStart,
        IReadOnlyDictionary<ushort, ushort> glyphIdMap)
    {
        ushort startGlyph = ReadU16(gdef, classStart + 2);
        ushort glyphCount = ReadU16(gdef, classStart + 4);
        if ((uint)classStart + 6 + (uint)glyphCount * 2 > (uint)gdef.Length)
            throw new InvalidDataException("The GDEF GlyphClassDef format 1 table is truncated.");

        ushort? first = null;
        ushort? last = null;
        var classes = new Dictionary<ushort, ushort>();
        for (int i = 0; i < glyphCount; i++)
        {
            if (startGlyph > ushort.MaxValue - i)
                throw new InvalidDataException("The GDEF GlyphClassDef format 1 range is out of range.");
            ushort oldGlyph = checked((ushort)(startGlyph + i));
            ushort glyphClass = ReadU16(gdef, classStart + 6 + i * 2);
            if (glyphClass > 4)
                throw new InvalidDataException("A GDEF GlyphClassDef value is out of range.");
            if (glyphClass == 0)
                continue;
            if (glyphIdMap.TryGetValue(oldGlyph, out ushort newGlyph))
            {
                first ??= newGlyph;
                last = newGlyph;
                classes[newGlyph] = glyphClass;
            }
        }
        if (classes.Count == 0)
            return [];

        ushort startNew = first!.Value;
        using var output = new MemoryStream();
        WriteU16(output, 1);
        WriteU16(output, startNew);
        int count = last!.Value - startNew + 1;
        if (count < 1 || count > ushort.MaxValue)
            throw new InvalidDataException("The remapped GDEF format 1 range is invalid.");
        WriteU16(output, checked((ushort)count));
        for (int i = 0; i < count; i++)
        {
            ushort glyph = checked((ushort)(startNew + i));
            WriteU16(output, classes.TryGetValue(glyph, out ushort glyphClass) ? glyphClass : (ushort)0);
        }
        return BuildGdefTable(output.ToArray());
    }

    private static byte[] BuildGdefFormat2(
        byte[] gdef,
        int classStart,
        IReadOnlyDictionary<ushort, ushort> glyphIdMap)
    {
        ushort rangeCount = ReadU16(gdef, classStart + 2);
        if ((uint)classStart + 4 + (uint)rangeCount * 6 > (uint)gdef.Length)
            throw new InvalidDataException("The GDEF GlyphClassDef format 2 table is truncated.");

        var remapped = new List<(ushort Start, ushort End, ushort Class)>();
        for (int i = 0; i < rangeCount; i++)
        {
            int record = classStart + 4 + i * 6;
            ushort start = ReadU16(gdef, record);
            ushort end = ReadU16(gdef, record + 2);
            ushort glyphClass = ReadU16(gdef, record + 4);
            if (end < start)
                throw new InvalidDataException("A GDEF GlyphClassDef range is reversed.");
            if (glyphClass > 4)
                throw new InvalidDataException("A GDEF GlyphClassDef value is out of range.");
            if (i != 0)
            {
                int previous = classStart + 4 + (i - 1) * 6;
                ushort previousEnd = ReadU16(gdef, previous + 2);
                ushort previousStart = ReadU16(gdef, previous);
                if (previousStart > start || start <= previousEnd)
                    throw new InvalidDataException("GDEF GlyphClassDef ranges must be ordered and non-overlapping.");
            }

            var retained = new SortedSet<ushort>();
            for (int glyph = start; glyph <= end; glyph++)
            {
                if (glyphIdMap.TryGetValue((ushort)glyph, out ushort newGlyph))
                    retained.Add(newGlyph);
            }
            if (retained.Count == 0)
                continue;

            ushort rangeStart = retained.Min;
            ushort rangeEnd = rangeStart;
            foreach (ushort glyph in retained.Skip(1))
            {
                if (glyph == checked((ushort)(rangeEnd + 1)))
                    rangeEnd = glyph;
                else
                {
                    remapped.Add((rangeStart, rangeEnd, glyphClass));
                    rangeStart = rangeEnd = glyph;
                }
            }
            remapped.Add((rangeStart, rangeEnd, glyphClass));
        }
        if (remapped.Count == 0)
            return [];

        remapped.Sort((left, right) => left.Start.CompareTo(right.Start));
        var merged = new List<(ushort Start, ushort End, ushort Class)>();
        foreach (var range in remapped)
        {
            if (merged.Count != 0)
            {
                var previous = merged[^1];
                if (previous.End + 1 == range.Start && previous.Class == range.Class)
                {
                    merged[^1] = (previous.Start, range.End, previous.Class);
                    continue;
                }
            }
            merged.Add(range);
        }

        using var output = new MemoryStream();
        WriteU16(output, 2);
        WriteU16(output, checked((ushort)merged.Count));
        foreach (var range in merged)
        {
            WriteU16(output, range.Start);
            WriteU16(output, range.End);
            WriteU16(output, range.Class);
        }
        return BuildGdefTable(output.ToArray());
    }

    private static byte[] BuildGdefTable(byte[] glyphClassDef)
    {
        using var output = new MemoryStream();
        WriteU16(output, 1);
        WriteU16(output, 0);
        WriteU16(output, 12);
        WriteU16(output, 0);
        WriteU16(output, 0);
        WriteU16(output, 0);
        output.Write(glyphClassDef);
        return output.ToArray();
    }

    internal static byte[] BuildGpos(byte[] gpos, IReadOnlyDictionary<ushort, ushort> glyphIdMap)
    {
        ArgumentNullException.ThrowIfNull(gpos);
        ArgumentNullException.ThrowIfNull(glyphIdMap);
        if (gpos.Length < 10)
            throw new InvalidDataException("The GPOS table header is truncated.");

        ushort major = ReadU16(gpos, 0);
        ushort minor = ReadU16(gpos, 2);
        if (major != 1)
            throw new InvalidDataException("Unsupported GPOS major version.");
        int headerSize = minor == 1 ? 14 : 10;
        if (gpos.Length < headerSize)
            throw new InvalidDataException("The GPOS table header is truncated.");

        ushort featureOffset = ReadU16(gpos, 6);
        ushort lookupOffset = ReadU16(gpos, 8);
        if (featureOffset == 0 || lookupOffset == 0)
            return [];

        var kernLookupIndices = ReadFeatureLookupIndices(gpos, featureOffset, [0x6B65726E]);
        if (kernLookupIndices.Count == 0)
            return [];

        var lookupOffsets = ReadLookupOffsets(gpos, lookupOffset);
        var subtableBytes = new List<byte[]>();
        foreach (ushort lookupIndex in kernLookupIndices)
        {
            if (lookupIndex >= lookupOffsets.Count)
                continue;
            int lookupStart = lookupOffset + lookupOffsets[lookupIndex];
            if (lookupStart + 6 > gpos.Length)
                throw new InvalidDataException("A GPOS lookup is truncated.");
            ushort lookupType = ReadU16(gpos, lookupStart);
            if (lookupType != 2)
                continue;
            ushort subTableCount = ReadU16(gpos, lookupStart + 4);
            if (subTableCount == 0)
                continue;
            for (ushort i = 0; i < subTableCount; i++)
            {
                int offsetPos = lookupStart + 6 + i * 2;
                if (offsetPos + 2 > gpos.Length)
                    throw new InvalidDataException("A GPOS lookup offset array is truncated.");
                int subTableStart = lookupStart + ReadU16(gpos, offsetPos);
                byte[]? rebuilt = BuildPairPosFormat1(gpos, subTableStart, glyphIdMap);
                if (rebuilt is not null)
                    subtableBytes.Add(rebuilt);
            }
        }
        if (subtableBytes.Count == 0)
            return [];

        byte[] scriptList = BuildScriptList();
        byte[] featureList = BuildFeatureList(subtableBytes.Count, "kern");
        byte[] lookupList = BuildLookupList(subtableBytes, lookupType: 2);

        using var output = new MemoryStream();
        WriteU16(output, 1);
        WriteU16(output, minor);
        ushort gposHeaderSize = minor == 1 ? (ushort)14 : (ushort)10;
        WriteU16(output, gposHeaderSize);
        WriteU16(output, checked((ushort)(gposHeaderSize + scriptList.Length)));
        WriteU16(output, checked((ushort)(gposHeaderSize + scriptList.Length + featureList.Length)));
        if (minor == 1)
            WriteU32(output, 0);
        output.Write(scriptList);
        output.Write(featureList);
        output.Write(lookupList);
        foreach (byte[] subtable in subtableBytes)
        {
            // LookupList already contains offsets and subtable bytes are appended by
            // BuildLookupList, so no additional subtable stream bytes belong here.
        }
        return output.ToArray();
    }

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

    private static byte[]? BuildPairPosFormat1(
        byte[] gpos,
        int start,
        IReadOnlyDictionary<ushort, ushort> glyphIdMap)
    {
        if (start + 10 > gpos.Length)
            throw new InvalidDataException("A GPOS PairPos subtable is truncated.");
        if (ReadU16(gpos, start) != 1)
            return null;

        ushort coverageOffset = ReadU16(gpos, start + 2);
        ushort valueFormat1 = ReadU16(gpos, start + 4);
        ushort valueFormat2 = ReadU16(gpos, start + 6);
        ushort pairSetCount = ReadU16(gpos, start + 8);
        if ((valueFormat1 & 0xff0) != 0 || (valueFormat2 & 0xff0) != 0)
            throw new NotSupportedException("GPOS device-table ValueRecords cannot be subset.");
        if (pairSetCount == 0)
            return null;
        if (start + 10 + pairSetCount * 2 > gpos.Length)
            throw new InvalidDataException("A GPOS PairPos offset array is truncated.");

        ushort[] coverage = ReadCoverage(gpos, start + coverageOffset);
        if (coverage.Length != pairSetCount)
            return null;

        int value1Length = ValueRecordLength(valueFormat1);
        int value2Length = ValueRecordLength(valueFormat2);
        var coverageGlyphs = new List<ushort>();
        var pairSets = new List<byte[]>();
        for (ushort i = 0; i < pairSetCount; i++)
        {
            ushort firstOld = coverage[i];
            if (!glyphIdMap.TryGetValue(firstOld, out ushort firstNew))
                continue;
            int pairSetOffset = ReadU16(gpos, start + 10 + i * 2);
            int sourcePairSetStart = start + pairSetOffset;
            if (sourcePairSetStart + 2 > gpos.Length)
                throw new InvalidDataException("A GPOS PairSet is truncated.");
            ushort pairCount = ReadU16(gpos, sourcePairSetStart);
            int pairRecordLength = 2 + value1Length + value2Length;
            if ((uint)sourcePairSetStart + 2 + (ulong)pairCount * (uint)pairRecordLength > (ulong)gpos.Length)
                throw new InvalidDataException("A GPOS PairSet is truncated.");

            var pairs = new List<(ushort Second, byte[] Value)>();
            int pos = sourcePairSetStart + 2;
            for (ushort j = 0; j < pairCount; j++)
            {
                ushort secondOld = ReadU16(gpos, pos);
                pos += 2;
                byte[] value = new byte[value1Length + value2Length];
                if (value.Length != 0)
                {
                    if (pos + value.Length > gpos.Length)
                        throw new InvalidDataException("A GPOS PairValueRecord is truncated.");
                    gpos.AsSpan(pos, value.Length).CopyTo(value);
                    pos += value.Length;
                }
                if (glyphIdMap.TryGetValue(secondOld, out ushort secondNew))
                    pairs.Add((secondNew, value));
            }
            if (pairs.Count == 0)
                continue;
            pairs.Sort((left, right) => left.Second.CompareTo(right.Second));

            coverageGlyphs.Add(firstNew);
            using var pairSet = new MemoryStream();
            WriteU16(pairSet, checked((ushort)pairs.Count));
            foreach (var pair in pairs)
            {
                WriteU16(pairSet, pair.Second);
                pairSet.Write(pair.Value);
            }
            pairSets.Add(pairSet.ToArray());
        }
        if (pairSets.Count == 0)
            return null;

        byte[] coverageBytes = BuildCoverageFormat1(coverageGlyphs.ToArray());
        int coverageAndOffsetsLength = 10 + pairSets.Count * 2;
        ushort coverageStart = checked((ushort)coverageAndOffsetsLength);
        int pairSetStart = coverageStart + coverageBytes.Length;

        using var subtable = new MemoryStream();
        WriteU16(subtable, 1);
        WriteU16(subtable, coverageStart);
        WriteU16(subtable, valueFormat1);
        WriteU16(subtable, valueFormat2);
        WriteU16(subtable, checked((ushort)pairSets.Count));

        int pairOffset = pairSetStart;
        foreach (byte[] pairSet in pairSets)
        {
            WriteU16(subtable, checked((ushort)(pairOffset)));
            pairOffset += pairSet.Length;
        }
        subtable.Write(coverageBytes);
        foreach (byte[] pairSet in pairSets)
            subtable.Write(pairSet);
        return subtable.ToArray();
    }

    private static int ValueRecordLength(ushort valueFormat)
    {
        int length = 0;
        for (int bit = 0; bit < 4; bit++)
            if ((valueFormat & (1 << bit)) != 0)
                length += 2;
        return length;
    }

    private static byte[] BuildCoverageFormat1(ushort[] glyphs)
    {
        using var output = new MemoryStream();
        WriteU16(output, 1);
        WriteU16(output, checked((ushort)glyphs.Length));
        foreach (ushort glyph in glyphs)
            WriteU16(output, glyph);
        return output.ToArray();
    }

    private static byte[] BuildScriptList()
    {
        using var output = new MemoryStream();
        WriteU16(output, 0);
        return output.ToArray();
    }

    private static byte[] BuildFeatureList(int lookupCount, string featureTag = "liga")
    {
        using var output = new MemoryStream();
        WriteU16(output, 1);
        output.Write(System.Text.Encoding.ASCII.GetBytes(featureTag));
        WriteU16(output, 8);
        WriteU16(output, 0);
        WriteU16(output, checked((ushort)lookupCount));
        for (ushort i = 0; i < lookupCount; i++)
            WriteU16(output, i);
        return output.ToArray();
    }

    private static byte[] BuildLookupList(IReadOnlyList<byte[]> subtableBytes, ushort lookupType = 4)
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
            WriteU16(output, lookupType);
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
