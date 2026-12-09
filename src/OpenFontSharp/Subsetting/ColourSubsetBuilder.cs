using System.Buffers.Binary;

namespace OpenFontSharp.Subsetting;

/// <summary>Remaps COLR version 0 compatible records and preserves CPAL data.</summary>
internal static class ColourSubsetBuilder
{
    internal static (byte[]? Colr, byte[]? Cpal) Build(
        byte[]? colr,
        byte[]? cpal,
        IReadOnlyDictionary<ushort, ushort> glyphIdMap)
    {
        if (colr is null)
            return (null, cpal);
        if (colr.Length < 14)
            throw new InvalidDataException("The COLR table is truncated.");

        ushort version = ReadU16(colr, 0);
        if (version != 0)
            return (null, null);

        ushort baseCount = ReadU16(colr, 2);
        uint baseOffset = ReadU32(colr, 4);
        uint layerOffset = ReadU32(colr, 8);
        ushort layerCount = ReadU16(colr, 12);
        if (baseOffset > colr.Length || layerOffset > colr.Length ||
            baseOffset + (ulong)baseCount * 6 > (ulong)colr.Length ||
            layerOffset + (ulong)layerCount * 4 > (ulong)colr.Length)
            throw new InvalidDataException("COLR records lie outside the table.");
        if (baseOffset < 14 || layerOffset < 14)
            throw new InvalidDataException("COLR records overlap the header.");

        var bases = new List<(ushort Glyph, ushort First, ushort Count)>();
        for (int i = 0; i < baseCount; i++)
        {
            int pos = checked((int)baseOffset + i * 6);
            ushort glyph = ReadU16(colr, pos);
            ushort first = ReadU16(colr, pos + 2);
            ushort count = ReadU16(colr, pos + 4);
            if (first + (uint)count > layerCount)
                throw new InvalidDataException("A COLR base glyph references an invalid layer range.");
            if (glyphIdMap.TryGetValue(glyph, out ushort newGlyph))
                bases.Add((newGlyph, first, count));
        }

        bases.Sort((left, right) => left.Glyph.CompareTo(right.Glyph));

        var newLayerRecords = new List<byte[]>();
        var newBaseRecords = new List<(ushort Glyph, ushort First, ushort Count)>();
        ushort nextFirst = 0;
        foreach (var baseRecord in bases)
        {
            var retainedLayers = new List<byte[]>();
            for (int i = 0; i < baseRecord.Count; i++)
            {
                int pos = checked((int)layerOffset + (baseRecord.First + i) * 4);
                ushort layerGlyph = ReadU16(colr, pos);
                ushort paletteIndex = ReadU16(colr, pos + 2);
                if (!glyphIdMap.TryGetValue(layerGlyph, out ushort newLayerGlyph))
                    continue;
                retainedLayers.Add(BuildLayer(newLayerGlyph, paletteIndex));
            }
            if (retainedLayers.Count == 0)
                continue;
            ushort count = checked((ushort)retainedLayers.Count);
            newBaseRecords.Add((baseRecord.Glyph, nextFirst, count));
            newLayerRecords.AddRange(retainedLayers);
            nextFirst = checked((ushort)(nextFirst + count));
        }

        if (newBaseRecords.Count == 0)
            return (null, null);

        using var output = new MemoryStream();
        WriteU16(output, 0);
        WriteU16(output, checked((ushort)newBaseRecords.Count));
        WriteU32(output, 14);
        uint layerRecordOffset = checked((uint)(14 + newBaseRecords.Count * 6));
        WriteU32(output, layerRecordOffset);
        WriteU16(output, checked((ushort)newLayerRecords.Count));
        foreach (var baseRecord in newBaseRecords)
        {
            WriteU16(output, baseRecord.Glyph);
            WriteU16(output, baseRecord.First);
            WriteU16(output, baseRecord.Count);
        }
        foreach (byte[] layer in newLayerRecords)
            output.Write(layer);
        return (output.ToArray(), cpal);
    }

    private static byte[] BuildLayer(ushort glyph, ushort palette)
    {
        using var output = new MemoryStream();
        WriteU16(output, glyph);
        WriteU16(output, palette);
        return output.ToArray();
    }

    private static ushort ReadU16(byte[] data, int offset)
    {
        if ((uint)offset + 2 > (uint)data.Length)
            throw new InvalidDataException("The COLR table is truncated.");
        return BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));
    }

    private static uint ReadU32(byte[] data, int offset)
    {
        if ((uint)offset + 4 > (uint)data.Length)
            throw new InvalidDataException("The COLR table is truncated.");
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
