namespace OpenFontSharp;

/// <summary>Groups of optional font tables that can be omitted while reading a typeface.</summary>
[Flags]
public enum FontTableGroups
{
    /// <summary>Load all optional table groups.</summary>
    None = 0,
    /// <summary>Skip GDEF, GSUB, GPOS, BASE, and JSTF.</summary>
    AdvancedLayout = 1 << 0,
    /// <summary>Skip STAT and variation tables.</summary>
    Variation = 1 << 1,
    /// <summary>Skip COLR and CPAL. Bitmap data required for bitmap-only fonts is still loaded.</summary>
    Color = 1 << 2,
    /// <summary>Skip the SVG table.</summary>
    Svg = 1 << 3,
    /// <summary>Skip the MATH table.</summary>
    Math = 1 << 4,
    /// <summary>Skip gasp and TrueType hinting program tables.</summary>
    Hinting = 1 << 5,
    /// <summary>Skip vertical metrics and vertical device metrics tables.</summary>
    VerticalMetrics = 1 << 6
}

/// <summary>Controls how character-to-glyph lookup selects cmap subtables.</summary>
public enum CharacterMapMode
{
    /// <summary>Preserves the historical behavior of consulting multiple encodings.</summary>
    Legacy = 0,
    /// <summary>Uses one Unicode subtable and optional Unicode variation sequences.</summary>
    Unicode = 1
}

/// <summary>Options for reading a typeface, retaining source bytes, and selectively loading optional font tables.</summary>
/// <remarks>
/// Required metadata, character maps, horizontal metrics, and outline data are always loaded.
/// Original font bytes are retained by default for typeface-based subsetting.
/// The default skips no tables. Tables deliberately skipped are reported by
/// <see cref="Typeface.WasTableSkipped(string)"/>.
/// </remarks>
public sealed class FontReadOptions
{
    internal static FontReadOptions Default { get; } = new FontReadOptions();

    private const FontTableGroups AllGroups =
        FontTableGroups.AdvancedLayout |
        FontTableGroups.Variation |
        FontTableGroups.Color |
        FontTableGroups.Svg |
        FontTableGroups.Math |
        FontTableGroups.Hinting |
        FontTableGroups.VerticalMetrics;

    /// <summary>Gets or initializes whether to retain a detached copy of the original font bytes; defaults to true.</summary>
    /// <remarks>
    /// Set to false to reduce retained memory when the typeface will not be subset from its source.
    /// <see cref="Typeface.GetOriginalFontData"/> then returns null, and typeface-based subsetting is unavailable.
    /// WOFF2 decoding may still use temporary source data.
    /// </remarks>
    public bool RetainOriginalFontData { get; init; } = true;

    /// <summary>Gets or initializes the optional table groups to omit.</summary>
    public FontTableGroups SkipTableGroups { get; init; }

    /// <summary>Gets or initializes the character-map selection mode; defaults to legacy behavior.</summary>
    /// <remarks>
    /// Unicode mode selects one Unicode subtable and throws <see cref="OpenFontNotSupportedException"/>
    /// if none is present or the preferred subtable format is unsupported.
    /// </remarks>
    public CharacterMapMode CharacterMapMode { get; init; }

    /// <summary>Aligns TrueType components using child or parent outline and phantom points.</summary>
    /// <remarks>
    /// Defaults to false to preserve historical behavior. Parent phantom indices follow the complete
    /// composite outline; outline indices must refer to already incorporated components. Child
    /// vertical phantom points require loaded vertical metrics.
    /// Alignment uses unhinted default-instance outlines; component hinting and variable-instance
    /// adjustments are not applied. Existing XY-offset handling is unchanged.
    /// </remarks>
    public bool AlignCompositePoints { get; init; }

    /// <summary>Uses half the horizontal advance as the X coordinate of child vertical phantom points.</summary>
    /// <remarks>
    /// Defaults to false, placing these phantom points at X = 0 because the OpenType vertical
    /// metrics do not specify their X coordinate. This opt-in behavior matches the observed
    /// DirectWrite convention and requires <see cref="AlignCompositePoints"/>.
    /// </remarks>
    public bool UseHalfAdvanceWidthForVerticalPhantomX { get; init; }

    internal void Validate()
    {
        if ((SkipTableGroups & ~AllGroups) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(SkipTableGroups), "Unknown optional table group.");
        }
        if (CharacterMapMode is not (CharacterMapMode.Legacy or CharacterMapMode.Unicode))
        {
            throw new ArgumentOutOfRangeException(nameof(CharacterMapMode), "Unknown character-map mode.");
        }
        if (UseHalfAdvanceWidthForVerticalPhantomX && !AlignCompositePoints)
        {
            throw new ArgumentException(
                $"{nameof(UseHalfAdvanceWidthForVerticalPhantomX)} requires {nameof(AlignCompositePoints)}.",
                nameof(UseHalfAdvanceWidthForVerticalPhantomX));
        }
    }
}
