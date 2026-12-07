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

/// <summary>Options for selectively loading optional font tables.</summary>
/// <remarks>
/// Required metadata, character maps, horizontal metrics, and outline data are always loaded.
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

    /// <summary>Gets or initializes the optional table groups to omit.</summary>
    public FontTableGroups SkipTableGroups { get; init; }

    internal void Validate()
    {
        if ((SkipTableGroups & ~AllGroups) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(SkipTableGroups), "Unknown optional table group.");
        }
    }
}
