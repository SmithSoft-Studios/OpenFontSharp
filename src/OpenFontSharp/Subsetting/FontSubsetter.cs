using System.Buffers.Binary;
using OpenFontSharp.Tables.CFF;

namespace OpenFontSharp.Subsetting;

/// <summary>
/// Subsets a font by retaining only the specified glyphs, remapping glyph ids
/// contiguously, and rebuilding the affected tables.
/// </summary>
/// <remarks>
/// <para>
/// The default subset path copies glyph records verbatim from the source font. Tables
/// that describe the font as a whole (head, hhea, OS/2, name) are copied and patched
/// where the subset changes them, rather than synthesised, so nothing the original
/// declared — units per em, licensing bits, style — is silently altered.
/// </para>
/// <para>
/// Reduced subsets drop COLR and CPAL colour tables, retaining ordinary outlines rather
/// than flattening colour glyphs. The all-glyphs-retained fast path returns the original
/// font unchanged, including its colour tables.
/// </para>
/// <para>
/// Supported inputs: TrueType outlines (including variable fonts, whose default outlines
/// are used unless explicit axis coordinates are supplied), name-keyed or CID-keyed
/// CFF and CFF2 outlines (OpenType 'OTTO'), WOFF 1.0/2.0 wrapping either, and a collection member via
/// <see cref="Subset(byte[], int, ISet{ushort})"/>. Anything else throws
/// <see cref="NotSupportedException"/>: a subsetter that cannot copy outlines must not
/// hand back a font that merely looks valid.
/// CFF2 subsets are emitted as static CFF1 ('CFF ') outlines in an 'OTTO' font.
/// </para>
/// <para>
/// The <see cref="Subset(byte[], ISet{ushort}, IReadOnlyDictionary{string, float}, bool)"/>
/// overload first instantiates TrueType variable outlines, horizontal metrics and CVT
/// values at the supplied axis coordinates, then uses the same subset path. It produces
/// a static font without variation tables even when every glyph is retained.
/// </para>
/// </remarks>
public static class FontSubsetter
{
    /// <summary>
    /// Subsets a font from its raw bytes, retaining only the specified glyphs.
    /// </summary>
    /// <remarks>
    /// The output is always a plain sfnt font (never WOFF). When every glyph
    /// is retained, glyph IDs are unchanged and <see cref="SubsetResult.GlyphIdMap"/>
    /// is empty; CFF2 is still converted to static CFF1 outlines.
    /// </remarks>
    /// <param name="fontData">The original standalone font or WOFF1/WOFF2 bytes.</param>
    /// <param name="usedGlyphIds">Glyph IDs mapped or shaped against the original font.</param>
    /// <returns>The font bytes and old-to-new ID map; an empty map means IDs are unchanged.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="NotSupportedException">
    /// The font's format cannot be subset (collection without an index,
    /// or unrecognised data), or no WOFF2 Brotli hook is installed.
    /// </exception>
    /// <exception cref="InvalidDataException">The WOFF2 input is malformed.</exception>
    public static SubsetResult Subset(byte[] fontData, ISet<ushort> usedGlyphIds)
        => Subset(fontData, usedGlyphIds, includeUnicodeCmap: false);

    /// <summary>Instantiates a TrueType variable font at user-space axis coordinates, then subsets it.</summary>
    /// <param name="fontData">Original standalone sfnt or WOFF1/WOFF2 bytes, which are not modified.</param>
    /// <param name="usedGlyphIds">Glyph IDs from the original font.</param>
    /// <param name="axisCoordinates">Axis tags and finite user-space values before normalization and avar mapping. Omitted axes use their defaults; values are clamped to the axis range.</param>
    /// <param name="includeUnicodeCmap">Whether a reduced subset retains Unicode character mappings.</param>
    /// <returns>A static font and old-to-new glyph ID map; an empty map means IDs are unchanged.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An axis tag is unknown or a coordinate is not finite.</exception>
    /// <exception cref="InvalidDataException">A variation table or glyph is malformed.</exception>
    /// <exception cref="NotSupportedException">The input is not a supported TrueType outline font.</exception>
    public static SubsetResult Subset(
        byte[] fontData, ISet<ushort> usedGlyphIds,
        IReadOnlyDictionary<string, float> axisCoordinates, bool includeUnicodeCmap = false)
    {
        ArgumentNullException.ThrowIfNull(fontData);
        ArgumentNullException.ThrowIfNull(usedGlyphIds);
        ArgumentNullException.ThrowIfNull(axisCoordinates);
        byte[] sfnt = SfntContainers.Detect(fontData) switch
        {
            FontContainerFormat.TrueType => fontData,
            FontContainerFormat.Woff => SfntContainers.DecodeWoff(fontData),
            FontContainerFormat.Woff2 => WebFont.Woff2Converter.ToSfnt(fontData),
            _ => throw new NotSupportedException("Axis instantiation requires standalone TrueType outlines.")
        };
        return Subset(VariableFontInstancer.Instantiate(sfnt, axisCoordinates), usedGlyphIds, includeUnicodeCmap);
    }

    /// <summary>Subsets a font, optionally retaining Unicode character mappings.</summary>
    /// <param name="fontData">The original standalone font or WOFF1/WOFF2 bytes.</param>
    /// <param name="usedGlyphIds">Glyph IDs mapped or shaped against the original font.</param>
    /// <param name="includeUnicodeCmap">Whether to map Unicode characters of retained glyphs to their new IDs using cmap formats 4 and 12.</param>
    /// <returns>The font bytes and old-to-new ID map; an empty map means the font is unchanged.</returns>
    /// <remarks>Unchanged fonts are returned whole, including their original cmap. When all CFF2 glyphs are retained, the outlines are still normalized to static CFF1. Layout tables are not retained in subsets.</remarks>
    /// <exception cref="InvalidDataException">The selected source Unicode cmap or WOFF2 input is malformed.</exception>
    /// <exception cref="NotSupportedException">The input cannot be subset, the selected Unicode cmap format is unsupported, or its BMP mappings exceed the format 4 length limit.</exception>
    public static SubsetResult Subset(byte[] fontData, ISet<ushort> usedGlyphIds, bool includeUnicodeCmap)
        => Subset(fontData, usedGlyphIds, includeUnicodeCmap, preserveVerticalMetrics: false,
            includeLayoutTables: false, includeColourTables: false, includeBitmapTables: false);

    /// <summary>Subsets a font with optional Unicode cmap and supported layout-table retention.</summary>
    /// <param name="fontData">The original standalone font or WOFF1/WOFF2 bytes.</param>
    /// <param name="usedGlyphIds">Glyph IDs from the original font.</param>
    /// <param name="includeUnicodeCmap">Whether to retain Unicode cmap mappings.</param>
    /// <param name="includeLayoutTables">Whether to retain supported GSUB ligature lookups.</param>
    /// <returns>The subset font and glyph-ID remapping.</returns>
    public static SubsetResult Subset(
        byte[] fontData,
        ISet<ushort> usedGlyphIds,
        bool includeUnicodeCmap,
        bool includeLayoutTables)
        => Subset(fontData, usedGlyphIds, includeUnicodeCmap,
            preserveVerticalMetrics: false, includeLayoutTables, includeColourTables: false,
            includeBitmapTables: false);

    /// <summary>Subsets a font with optional Unicode cmap, layout and compatible COLR/CPAL retention.</summary>
    /// <param name="fontData">The original standalone font or WOFF1/WOFF2 bytes.</param>
    /// <param name="usedGlyphIds">Glyph IDs from the original font.</param>
    /// <param name="includeUnicodeCmap">Whether to retain Unicode cmap mappings.</param>
    /// <param name="includeLayoutTables">Whether to retain supported GSUB ligature lookups.</param>
    /// <param name="includeColourTables">Whether to retain compatible COLR v0 records and CPAL palettes.</param>
    /// <returns>The subset font and glyph-ID remapping.</returns>
    public static SubsetResult Subset(
        byte[] fontData,
        ISet<ushort> usedGlyphIds,
        bool includeUnicodeCmap,
        bool includeLayoutTables,
        bool includeColourTables)
        => Subset(fontData, usedGlyphIds, includeUnicodeCmap,
            preserveVerticalMetrics: false, includeLayoutTables, includeColourTables,
            includeBitmapTables: false);

    /// <summary>Subsets a font with optional layout, colour and bitmap-table retention controls.</summary>
    /// <param name="fontData">The original standalone font or WOFF1/WOFF2 bytes.</param>
    /// <param name="usedGlyphIds">Glyph IDs mapped or shaped against the original font.</param>
    /// <param name="includeUnicodeCmap">Whether to retain Unicode cmap mappings.</param>
    /// <param name="includeLayoutTables">Whether to retain supported GSUB ligature and GPOS lookups.</param>
    /// <param name="includeColourTables">Whether to retain compatible COLR v0 and CPAL tables.</param>
    /// <param name="includeBitmapTables">Whether to enable opt-in CBLC/CBDT handling.</param>
    /// <returns>The subset font and old-to-new glyph-ID map.</returns>
    public static SubsetResult Subset(
        byte[] fontData,
        ISet<ushort> usedGlyphIds,
        bool includeUnicodeCmap,
        bool includeLayoutTables,
        bool includeColourTables,
        bool includeBitmapTables)
        => Subset(fontData, usedGlyphIds, includeUnicodeCmap,
            preserveVerticalMetrics: false, includeLayoutTables, includeColourTables,
            includeBitmapTables);

    private static SubsetResult Subset(
        byte[] fontData,
        ISet<ushort> usedGlyphIds,
        bool includeUnicodeCmap,
        bool preserveVerticalMetrics,
        bool includeLayoutTables,
        bool includeColourTables,
        bool includeBitmapTables)
    {
        ArgumentNullException.ThrowIfNull(fontData);
        ArgumentNullException.ThrowIfNull(usedGlyphIds);

        switch (SfntContainers.Detect(fontData))
        {
            case FontContainerFormat.TrueType:
            case FontContainerFormat.OpenTypeCff:
                return SubsetSfnt(fontData, usedGlyphIds, includeUnicodeCmap, preserveVerticalMetrics, includeLayoutTables, includeColourTables, includeBitmapTables);

            case FontContainerFormat.Woff:
                byte[] sfnt;
                try
                {
                    sfnt = SfntContainers.DecodeWoff(fontData);
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException)
                {
                    throw new NotSupportedException("The WOFF font could not be decoded, so it cannot be subset.", ex);
                }
                return SubsetSfnt(sfnt, usedGlyphIds, includeUnicodeCmap, preserveVerticalMetrics, includeLayoutTables, includeColourTables, includeBitmapTables);

            case FontContainerFormat.Collection:
                throw new NotSupportedException(
                    "The data is a font collection (TTC). Subset one of its fonts with " +
                    "FontSubsetter.Subset(fontData, fontIndex, usedGlyphIds).");

            case FontContainerFormat.Woff2:
                return SubsetSfnt(WebFont.Woff2Converter.ToSfnt(fontData), usedGlyphIds, includeUnicodeCmap, preserveVerticalMetrics, includeLayoutTables, includeColourTables, includeBitmapTables);

            default:
                throw new NotSupportedException(
                    "The data is not a recognised font (expected a TrueType, OpenType, TTC or WOFF signature).");
        }
    }

    /// <summary>
    /// Subsets one font of a TrueType/OpenType collection (TTC).
    /// </summary>
    /// <param name="fontData">The complete collection bytes.</param>
    /// <param name="fontIndex">The zero-based collection member index.</param>
    /// <param name="usedGlyphIds">Glyph IDs from the selected original member.</param>
    /// <returns>The standalone member subset and ID remapping.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="NotSupportedException">The data is not a collection, or the chosen font cannot be subset.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fontIndex"/> is not in the collection.</exception>
    public static SubsetResult Subset(byte[] fontData, int fontIndex, ISet<ushort> usedGlyphIds)
        => Subset(fontData, fontIndex, usedGlyphIds, includeUnicodeCmap: false);

    /// <summary>Subsets a collection member, optionally retaining Unicode character mappings.</summary>
    /// <param name="fontData">The complete collection bytes.</param>
    /// <param name="fontIndex">The zero-based collection member index.</param>
    /// <param name="usedGlyphIds">Glyph IDs from the selected original member.</param>
    /// <param name="includeUnicodeCmap">Whether to write Unicode cmap formats 4 and 12 for retained glyphs.</param>
    /// <returns>The standalone member subset and ID remapping; an empty map means the member is unchanged.</returns>
    /// <exception cref="InvalidDataException">The selected source Unicode cmap is malformed.</exception>
    /// <exception cref="NotSupportedException">The input cannot be subset, or its Unicode cmap cannot be retained.</exception>
    public static SubsetResult Subset(byte[] fontData, int fontIndex, ISet<ushort> usedGlyphIds, bool includeUnicodeCmap)
    {
        ArgumentNullException.ThrowIfNull(fontData);
        ArgumentNullException.ThrowIfNull(usedGlyphIds);

        if (SfntContainers.Detect(fontData) != FontContainerFormat.Collection)
            throw new NotSupportedException("A font index can only be given for a font collection (TTC).");

        byte[] member;
        try
        {
            member = SfntContainers.ExtractFromCollection(fontData, fontIndex);
        }
        catch (InvalidDataException ex)
        {
            throw new NotSupportedException("The font collection is malformed, so it cannot be subset.", ex);
        }

        return Subset(member, usedGlyphIds, includeUnicodeCmap);
    }

    /// <summary>
    /// Subsets a parsed font from the original bytes it was read from.
    /// </summary>
    /// <param name="typeface">The original parsed font with retained source bytes.</param>
    /// <param name="usedGlyphIds">Glyph IDs mapped or shaped against that font.</param>
    /// <returns>The standalone subset and ID remapping.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="NotSupportedException">
    /// The typeface holds no original bytes because retention was disabled, the source was not seekable, or capture failed,
    /// or its format cannot be subset.
    /// </exception>
    public static SubsetResult Subset(Typeface typeface, ISet<ushort> usedGlyphIds)
        => Subset(typeface, usedGlyphIds, includeUnicodeCmap: false);

    /// <summary>Subsets a parsed font, optionally retaining Unicode character mappings.</summary>
    /// <param name="typeface">The original parsed font with retained source bytes.</param>
    /// <param name="usedGlyphIds">Glyph IDs mapped or shaped against that font.</param>
    /// <param name="includeUnicodeCmap">Whether to write Unicode cmap formats 4 and 12 for retained glyphs.</param>
    /// <returns>The standalone subset and ID remapping; an empty map means the font is unchanged.</returns>
    /// <exception cref="InvalidDataException">The selected source Unicode cmap or WOFF2 input is malformed.</exception>
    /// <exception cref="NotSupportedException">The input cannot be subset, or its Unicode cmap cannot be retained.</exception>
    public static SubsetResult Subset(Typeface typeface, ISet<ushort> usedGlyphIds, bool includeUnicodeCmap)
        => Subset(typeface, usedGlyphIds, includeUnicodeCmap, includeLayoutTables: false);

    /// <summary>Subsets a parsed font with optional Unicode cmap and supported layout-table retention.</summary>
    /// <param name="typeface">The parsed font with retained source bytes.</param>
    /// <param name="usedGlyphIds">Glyph IDs from the original font.</param>
    /// <param name="includeUnicodeCmap">Whether to retain Unicode cmap mappings.</param>
    /// <param name="includeLayoutTables">Whether to retain supported GSUB ligature lookups.</param>
    /// <returns>The subset font and glyph-ID remapping.</returns>
    public static SubsetResult Subset(
        Typeface typeface,
        ISet<ushort> usedGlyphIds,
        bool includeUnicodeCmap,
        bool includeLayoutTables)
        => Subset(typeface, usedGlyphIds, includeUnicodeCmap, includeLayoutTables, includeColourTables: false);

    /// <summary>Subsets a parsed font with optional Unicode cmap, layout, and compatible color-table retention.</summary>
    /// <param name="typeface">The parsed font with retained source bytes.</param>
    /// <param name="usedGlyphIds">Glyph IDs mapped or shaped against the original font.</param>
    /// <param name="includeUnicodeCmap">Whether to write Unicode cmap formats 4 and 12 for retained glyphs.</param>
    /// <param name="includeLayoutTables">Whether to retain supported GSUB ligature lookups.</param>
    /// <param name="includeColourTables">Whether to retain compatible COLR v0 records and CPAL palettes.</param>
    /// <returns>The subset font and old-to-new glyph-ID map.</returns>
    public static SubsetResult Subset(
        Typeface typeface,
        ISet<ushort> usedGlyphIds,
        bool includeUnicodeCmap,
        bool includeLayoutTables,
        bool includeColourTables)
        => Subset(typeface, usedGlyphIds, includeUnicodeCmap, includeLayoutTables,
            includeColourTables, includeBitmapTables: false);

    /// <summary>Subsets a parsed font with optional layout, colour and bitmap-table controls.</summary>
    /// <param name="typeface">The parsed font with retained source bytes.</param>
    /// <param name="usedGlyphIds">Glyph IDs mapped or shaped against the original font.</param>
    /// <param name="includeUnicodeCmap">Whether to retain Unicode cmap mappings.</param>
    /// <param name="includeLayoutTables">Whether to retain supported GSUB ligature and GPOS lookups.</param>
    /// <param name="includeColourTables">Whether to retain compatible COLR v0 and CPAL tables.</param>
    /// <param name="includeBitmapTables">Whether to enable opt-in CBLC/CBDT handling.</param>
    /// <returns>The subset font and old-to-new glyph-ID map.</returns>
    public static SubsetResult Subset(
        Typeface typeface,
        ISet<ushort> usedGlyphIds,
        bool includeUnicodeCmap,
        bool includeLayoutTables,
        bool includeColourTables,
        bool includeBitmapTables)
    {
        ArgumentNullException.ThrowIfNull(typeface);

        var original = typeface._originalFontData;
        if (original is not { Length: > 0 })
        {
            throw new NotSupportedException(
                "The typeface does not retain its original font bytes, and outlines cannot be copied from the parsed model. " +
                "Read it with RetainOriginalFontData enabled or pass the font bytes instead.");
        }

        var result = Subset(original, usedGlyphIds, includeUnicodeCmap,
            typeface._alignCompositePoints && !typeface.WasTableSkipped("vmtx"),
            includeLayoutTables,
            includeColourTables,
            includeBitmapTables);
        return ReferenceEquals(result.FontData, original)
            ? result with { FontData = (byte[])original.Clone() }
            : result;
    }

    private static bool HasBitmapTables(byte[] fontData)
    {
        if (fontData.Length < 12)
            return false;
        ushort count = BinaryPrimitives.ReadUInt16BigEndian(fontData.AsSpan(4));
        if (count > 4096 || 12 + count * 16 > fontData.Length)
            return false;
        for (int i = 0; i < count; i++)
        {
            int record = 12 + i * 16;
            ReadOnlySpan<byte> tag = fontData.AsSpan(record, 4);
            if (tag.SequenceEqual("CBLC"u8) || tag.SequenceEqual("CBDT"u8) ||
                tag.SequenceEqual("EBLC"u8) || tag.SequenceEqual("EBDT"u8))
                return true;
        }
        return false;
    }

    private static SubsetResult SubsetSfnt(
        byte[] fontData,
        ISet<ushort> usedGlyphIds,
        bool includeUnicodeCmap,
        bool preserveVerticalMetrics,
        bool includeLayoutTables,
        bool includeColourTables,
        bool includeBitmapTables)
    {
        var tables = RawTtfTables.TryRead(fontData);
        if (tables is null)
        {
            if (includeBitmapTables && HasBitmapTables(fontData))
            {
                int numGlyphs = RawTtfTables.TryReadGlyphCount(fontData);
                bool requestsAll = usedGlyphIds.Count >= numGlyphs &&
                                   Enumerable.Range(0, numGlyphs).All(i => usedGlyphIds.Contains((ushort)i));
                if (requestsAll)
                    return Unchanged(fontData);
                var (bitmapFont, bitmapMap) = BitmapSubsetBuilder.Build(
                    fontData, usedGlyphIds, includeUnicodeCmap);
                return new SubsetResult(
                    FontData: bitmapFont,
                    GlyphIdMap: bitmapMap,
                    RetainedGlyphCount: bitmapMap.Count,
                    OriginalGlyphCount: numGlyphs,
                    SubsetPrefix: GenerateSubsetPrefix());
            }
            // A TrueType-flavoured font without usable glyf/loca (bitmap-only, or a
            // table directory we cannot follow). Returned whole, its outlines — if
            // any — are intact; the caller sees an empty map and embeds the full font.
            return Unchanged(fontData);
        }

        return tables.IsCff
            ? SubsetCff(tables, usedGlyphIds, includeUnicodeCmap, includeLayoutTables, includeColourTables)
            : SubsetTrueType(tables, usedGlyphIds, includeUnicodeCmap, preserveVerticalMetrics, includeLayoutTables, includeColourTables);
    }

    private static SubsetResult SubsetCff(
        RawTtfTables tables,
        ISet<ushort> usedGlyphIds,
        bool includeUnicodeCmap,
        bool includeLayoutTables,
        bool includeColourTables)
    {
        bool cff2 = tables.Has("CFF2");
        if (!cff2 && !tables.Has("CFF "))
            throw new NotSupportedException("The font has no supported CFF outline table.");

        // Start with .notdef and the requested glyphs; CFF seac dependencies are added
        // by the builder before the subset and glyph-id map are written.
        var needed = new SortedSet<ushort> { 0 };
        foreach (var glyphId in usedGlyphIds)
        {
            if (glyphId < tables.NumGlyphs)
                needed.Add(glyphId);
        }

        var retained = needed.ToList();
        if (!cff2 && retained.Count >= tables.NumGlyphs)
            return Unchanged(tables);

        byte[] cff = cff2
            ? Cff2DefaultInstanceConverter.ConvertToCff1(tables.TableBytes("CFF2"))
            : tables.TableBytes("CFF ");
        var cffSubset = CffSubsetBuilder.Build(cff, retained, out var expanded);
        if (!cff2 && expanded.Count >= tables.NumGlyphs)
            return Unchanged(tables);

        // A CFF2 font is always rewritten as static CFF1; keeping every glyph leaves the IDs unchanged.
        var glyphIdMap = expanded.Count >= tables.NumGlyphs ? [] : BuildGlyphIdMap(expanded);

        var writer = new TtfWriter(TtfWriter.CffVersion);
        writer.AddTable("head", BuildHead(tables, longLoca: false));
        writer.AddTable("CFF ", cffSubset);

        return Finish(writer, tables, expanded, glyphIdMap, includeUnicodeCmap, includeLayoutTables, includeColourTables);
    }

    private static SubsetResult SubsetTrueType(
        RawTtfTables tables,
        ISet<ushort> usedGlyphIds,
        bool includeUnicodeCmap,
        bool preserveVerticalMetrics,
        bool includeLayoutTables,
        bool includeColourTables)
    {
        var retained = GlyfSubsetBuilder.CollectGlyphs(tables, usedGlyphIds);
        if (retained.Count >= tables.NumGlyphs)
            return Unchanged(tables);

        var glyphIdMap = BuildGlyphIdMap(retained);
        var (glyf, loca) = GlyfSubsetBuilder.Build(tables, retained, glyphIdMap);

        var writer = new TtfWriter();
        writer.AddTable("head", BuildHead(tables, longLoca: true));
        writer.AddTable("glyf", glyf);
        writer.AddTable("loca", loca);
        if (preserveVerticalMetrics && tables.Has("vhea") && tables.Has("vmtx"))
        {
            var (vhea, vmtx) = BuildVerticalMetrics(tables, retained);
            writer.AddTable("vhea", vhea);
            writer.AddTable("vmtx", vmtx);
        }

        // Hinting is glyph-independent and survives subsetting unchanged.
        CopyIfPresent(writer, tables, "cvt ");
        CopyIfPresent(writer, tables, "fpgm");
        CopyIfPresent(writer, tables, "prep");
        CopyIfPresent(writer, tables, "gasp");

        // Variation tables (fvar, gvar, HVAR, ...) are deliberately not copied: the
        // glyf outlines are the default instance, and that is what the subset holds.
        return Finish(writer, tables, retained, glyphIdMap, includeUnicodeCmap, includeLayoutTables, includeColourTables);
    }

    /// <summary>Adds the tables shared by both outline formats and builds the result.</summary>
    private static SubsetResult Finish(
        TtfWriter writer, RawTtfTables tables, IReadOnlyList<ushort> retained, Dictionary<ushort, ushort> glyphIdMap,
        bool includeUnicodeCmap,
        bool includeLayoutTables,
        bool includeColourTables)
    {
        writer.AddTable("hhea", BuildHhea(tables, retained.Count));
        writer.AddTable("maxp", BuildMaxp(tables, retained.Count));
        writer.AddTable("hmtx", BuildHmtx(tables, retained));

        // Carried across unchanged when present: these describe the font, not its glyphs.
        CopyIfPresent(writer, tables, "OS/2");
        CopyIfPresent(writer, tables, "name");

        // post is replaced with a minimal version 3 table: glyph names are large and a
        // PDF embedding never needs them.
        writer.AddTable("post", BuildMinimalPost());

        // cmap is rebuilt against the new glyph ids. PDF Type0/Identity-H embedding does
        // not consult it, but a font carrying a stale cmap is invalid on its own terms.
        writer.AddTable("cmap", includeUnicodeCmap
            ? UnicodeCmapBuilder.Build(tables.TableBytes("cmap"), glyphIdMap)
            : BuildIdentityCmap(retained, glyphIdMap));

        if (includeLayoutTables && tables.Has("GSUB"))
        {
            byte[] gsub = LayoutSubsetBuilder.BuildGsub(tables.TableBytes("GSUB"), glyphIdMap);
            if (gsub.Length != 0)
                writer.AddTable("GSUB", gsub);
        }
        if (includeLayoutTables && tables.Has("GPOS"))
        {
            byte[] gpos = LayoutSubsetBuilder.BuildGpos(tables.TableBytes("GPOS"), glyphIdMap);
            if (gpos.Length != 0)
                writer.AddTable("GPOS", gpos);
        }
        if (includeLayoutTables && tables.Has("GDEF"))
        {
            byte[] gdef = LayoutSubsetBuilder.BuildGdef(tables.TableBytes("GDEF"), glyphIdMap);
            if (gdef.Length != 0)
                writer.AddTable("GDEF", gdef);
        }
        if (includeColourTables)
        {
            if (tables.Has("COLR") || tables.Has("CPAL"))
            {
                var (colr, cpal) = ColourSubsetBuilder.Build(
                    tables.Has("COLR") ? tables.TableBytes("COLR") : null,
                    tables.Has("CPAL") ? tables.TableBytes("CPAL") : null,
                    glyphIdMap);
                if (colr is not null)
                    writer.AddTable("COLR", colr);
                if (cpal is not null)
                    writer.AddTable("CPAL", cpal);
            }
        }

        return new SubsetResult(
            FontData: writer.Build(),
            GlyphIdMap: glyphIdMap,
            RetainedGlyphCount: retained.Count,
            OriginalGlyphCount: tables.NumGlyphs,
            SubsetPrefix: GenerateSubsetPrefix());
    }

    private static Dictionary<ushort, ushort> BuildGlyphIdMap(IReadOnlyList<ushort> retained)
    {
        var glyphIdMap = new Dictionary<ushort, ushort>(retained.Count);
        for (int i = 0; i < retained.Count; i++)
            glyphIdMap[retained[i]] = (ushort)i;
        return glyphIdMap;
    }

    /// <summary>Generates a six-character subset prefix per the PDF spec, e.g. "ABCDEF+".</summary>
    public static string GenerateSubsetPrefix()
    {
        var chars = new char[7];
        for (int i = 0; i < 6; i++)
            chars[i] = (char)('A' + Random.Shared.Next(26));
        chars[6] = '+';
        return new string(chars);
    }

    /// <summary>
    /// Returns the font as-is. The empty glyph map is how a caller detects that no
    /// subset was produced; the counts still report the real glyph total, because an
    /// unchanged font retains every glyph it had.
    /// </summary>
    private static SubsetResult Unchanged(RawTtfTables tables) => Unchanged(tables.FontData);

    private static SubsetResult Unchanged(byte[] fontData)
    {
        int glyphCount = RawTtfTables.TryReadGlyphCount(fontData);

        return new SubsetResult(
            FontData: fontData,
            GlyphIdMap: [],
            RetainedGlyphCount: glyphCount,
            OriginalGlyphCount: glyphCount,
            SubsetPrefix: GenerateSubsetPrefix());
    }

    private static void CopyIfPresent(TtfWriter writer, RawTtfTables tables, string tag)
    {
        if (tables.Has(tag))
            writer.AddTable(tag, tables.TableBytes(tag));
    }

    /// <summary>Copies head, optionally forcing long loca offsets to match what the glyf builder writes.</summary>
    private static byte[] BuildHead(RawTtfTables tables, bool longLoca)
    {
        var head = tables.TableBytes("head");

        // checkSumAdjustment must be zeroed; the writer recomputes it.
        head[8] = head[9] = head[10] = head[11] = 0;

        if (longLoca)
        {
            // indexToLocFormat = 1 (long offsets)
            head[50] = 0;
            head[51] = 1;
        }

        return head;
    }

    /// <summary>Copies hhea, patching the number of horizontal metrics.</summary>
    private static byte[] BuildHhea(RawTtfTables tables, int retainedCount)
    {
        var hhea = tables.TableBytes("hhea");
        if (hhea.Length < 36)
            throw new InvalidDataException("The hhea table is shorter than the 36 bytes the specification requires.");

        hhea[34] = (byte)(retainedCount >> 8);
        hhea[35] = (byte)(retainedCount & 0xFF);
        return hhea;
    }

    /// <summary>Copies maxp, patching the glyph count.</summary>
    private static byte[] BuildMaxp(RawTtfTables tables, int retainedCount)
    {
        var maxp = tables.TableBytes("maxp");
        if (maxp.Length < 6)
            return maxp;

        maxp[4] = (byte)(retainedCount >> 8);
        maxp[5] = (byte)(retainedCount & 0xFF);
        return maxp;
    }

    private static (byte[] Header, byte[] Metrics) BuildVerticalMetrics(RawTtfTables tables, IReadOnlyList<ushort> retained)
    {
        byte[] header = tables.TableBytes("vhea");
        byte[] source = tables.TableBytes("vmtx");
        if (header.Length < 36)
            throw new InvalidDataException("The vertical header is truncated.");
        int count = RawTtfTables.ReadU16(header, 34);
        if (count == 0 || count > tables.NumGlyphs)
            throw new InvalidDataException("The vertical metric count is out of range.");
        if (source.Length < count * 4 + (tables.NumGlyphs - count) * 2)
            throw new InvalidDataException("The vertical metrics table is truncated.");
        byte[] metrics = new byte[retained.Count * 4];
        int maxAdvance = 0, minTop = int.MaxValue, minBottom = int.MaxValue, maxExtent = int.MinValue;
        for (int i = 0; i < retained.Count; i++)
        {
            int glyphId = retained[i];
            int advanceOffset = Math.Min(glyphId, count - 1) * 4;
            int bearingOffset = glyphId < count ? glyphId * 4 + 2 : count * 4 + (glyphId - count) * 2;
            ushort advance = RawTtfTables.ReadU16(source, advanceOffset);
            short top = RawTtfTables.ReadI16(source, bearingOffset);
            BinaryPrimitives.WriteUInt16BigEndian(metrics.AsSpan(i * 4), advance);
            BinaryPrimitives.WriteInt16BigEndian(metrics.AsSpan(i * 4 + 2), top);
            ReadOnlySpan<byte> glyph = tables.GlyphRecord((ushort)glyphId);
            if (!glyph.IsEmpty && glyph.Length < 10)
                throw new InvalidDataException("The glyph record is truncated.");
            int height = glyph.IsEmpty ? 0
                : BinaryPrimitives.ReadInt16BigEndian(glyph[8..])
                    - BinaryPrimitives.ReadInt16BigEndian(glyph[4..]);
            maxAdvance = Math.Max(maxAdvance, advance);
            minTop = Math.Min(minTop, top);
            minBottom = Math.Min(minBottom, advance - top - height);
            maxExtent = Math.Max(maxExtent, top + height);
        }
        if (minBottom < short.MinValue || minBottom > short.MaxValue ||
            maxExtent < short.MinValue || maxExtent > short.MaxValue)
            throw new InvalidDataException("Subset vertical metric bounds are out of range.");
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(10), (ushort)maxAdvance);
        BinaryPrimitives.WriteInt16BigEndian(header.AsSpan(12), (short)minTop);
        BinaryPrimitives.WriteInt16BigEndian(header.AsSpan(14), (short)minBottom);
        BinaryPrimitives.WriteInt16BigEndian(header.AsSpan(16), (short)maxExtent);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(34), (ushort)retained.Count);
        return (header, metrics);
    }

    /// <summary>
    /// Rebuilds hmtx with one full metric per retained glyph, carrying each glyph's
    /// original advance width and left side bearing.
    /// </summary>
    private static byte[] BuildHmtx(RawTtfTables tables, IReadOnlyList<ushort> retained)
    {
        var hmtxSpan = tables.Span("hmtx");
        var hmtx = tables.TableBytes("hmtx");
        var hheaBytes = tables.TableBytes("hhea");

        int originalMetricCount = hheaBytes.Length >= 36
            ? RawTtfTables.ReadU16(hheaBytes, 34)
            : 0;

        var output = new byte[retained.Count * 4];

        for (int i = 0; i < retained.Count; i++)
        {
            ushort glyphId = retained[i];
            ushort advance = 0;
            short lsb = 0;

            if (originalMetricCount > 0 && hmtxSpan.Length > 0)
            {
                if (glyphId < originalMetricCount)
                {
                    int offset = glyphId * 4;
                    if (offset + 4 <= hmtx.Length)
                    {
                        advance = RawTtfTables.ReadU16(hmtx, offset);
                        lsb = RawTtfTables.ReadI16(hmtx, offset + 2);
                    }
                }
                else
                {
                    // Monospaced tail: the last full metric supplies the advance and
                    // the trailing array supplies this glyph's side bearing.
                    int lastMetric = (originalMetricCount - 1) * 4;
                    if (lastMetric + 4 <= hmtx.Length)
                        advance = RawTtfTables.ReadU16(hmtx, lastMetric);

                    int lsbOffset = (originalMetricCount * 4) + ((glyphId - originalMetricCount) * 2);
                    if (lsbOffset + 2 <= hmtx.Length)
                        lsb = RawTtfTables.ReadI16(hmtx, lsbOffset);
                }
            }

            output[i * 4] = (byte)(advance >> 8);
            output[(i * 4) + 1] = (byte)(advance & 0xFF);
            output[(i * 4) + 2] = (byte)((lsb >> 8) & 0xFF);
            output[(i * 4) + 3] = (byte)(lsb & 0xFF);
        }

        return output;
    }

    /// <summary>Minimal version 3.0 post table, which carries no glyph names.</summary>
    private static byte[] BuildMinimalPost()
    {
        var post = new byte[32];
        post[0] = 0x00;
        post[1] = 0x03;
        post[2] = 0x00;
        post[3] = 0x00;
        return post;
    }

    /// <summary>
    /// Builds a format 4 cmap with only the terminator segment.
    /// Identity-H embedding addresses glyphs directly and does not use Unicode cmap lookup.
    /// </summary>
    private static byte[] BuildIdentityCmap(
        IReadOnlyList<ushort> retained, IReadOnlyDictionary<ushort, ushort> glyphIdMap)
    {
        _ = retained;
        _ = glyphIdMap;

        // A single-segment format 4 table with only the required terminator segment.
        // segCountX2 = 2, one segment ending at 0xFFFF mapping to glyph 0.
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);

        WriteBE16(w, 0);       // version
        WriteBE16(w, 1);       // numTables
        WriteBE16(w, 3);       // platformID = Windows
        WriteBE16(w, 1);       // encodingID = Unicode BMP
        WriteBE32(w, 12);      // offset to the subtable

        WriteBE16(w, 4);       // format
        WriteBE16(w, 24);      // length
        WriteBE16(w, 0);       // language
        WriteBE16(w, 2);       // segCountX2
        WriteBE16(w, 2);       // searchRange
        WriteBE16(w, 0);       // entrySelector
        WriteBE16(w, 0);       // rangeShift
        WriteBE16(w, 0xFFFF);  // endCode[0]
        WriteBE16(w, 0);       // reservedPad
        WriteBE16(w, 0xFFFF);  // startCode[0]
        WriteBE16(w, 1);       // idDelta[0]
        WriteBE16(w, 0);       // idRangeOffset[0]

        return ms.ToArray();
    }

    private static void WriteBE16(BinaryWriter w, ushort value)
    {
        w.Write((byte)(value >> 8));
        w.Write((byte)(value & 0xFF));
    }

    private static void WriteBE32(BinaryWriter w, uint value)
    {
        w.Write((byte)(value >> 24));
        w.Write((byte)(value >> 16));
        w.Write((byte)(value >> 8));
        w.Write((byte)(value & 0xFF));
    }
}
