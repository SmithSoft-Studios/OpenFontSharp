using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using OpenFontSharp;
using OpenFontSharp.Shaping;
using OpenFontSharp.Subsetting;
using OpenFontSharp.WebFont;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string root = args.Length == 0 ? Directory.GetCurrentDirectory() : Path.GetFullPath(args[0]);
bool longShaping = args.Length > 1 && args[1] == "--long-shaping";
bool woff2Loading = args.Length > 1 && args[1] == "--woff2-loading";
bool trueTypeLoading = args.Length > 1 && args[1] == "--truetype-loading";
bool alignmentLoading = args.Length > 1 && args[1] == "--alignment-loading";
bool shapingScaling = args.Length > 1 && args[1] == "--shaping-scaling";
bool sourceRetention = args.Length > 1 && args[1] == "--source-retention";
string fonts = Path.Combine(root, "src", "OpenFontSharp.Tests", "Resources", "Fonts");
string[] paths =
[
    Path.Combine(fonts, "TTF", "Roboto", "Roboto-Regular.ttf"),
    Path.Combine(fonts, "TTF", "Shantell_Sans", "static", "ShantellSans-Regular.ttf"),
    Path.Combine(fonts, "OTF", "great-vibes", "GreatVibes-Regular.otf")
];
if (trueTypeLoading)
{
    foreach (string path in paths.Take(2))
    {
        byte[] bytes = File.ReadAllBytes(path);
        Typeface LoadTrueTypeFont() => new OpenFontReader().ReadWithOptions(new MemoryStream(bytes),
            new FontReadOptions { SkipTableGroups = FontTableGroups.AdvancedLayout })
            ?? throw new InvalidDataException("Font failed to load.");
        Console.WriteLine($"\n{Path.GetFileName(path)} ({bytes.Length} bytes)");
        Measure("load/TrueType/no-advanced-layout", 300, () => LoadTrueTypeFont());
    }
    return;
}
if (alignmentLoading)
{
    foreach (string path in paths.Take(2))
    {
        byte[] bytes = File.ReadAllBytes(path);
        Typeface Load(bool align) => new OpenFontReader().ReadWithOptions(new MemoryStream(bytes),
            new FontReadOptions
            {
                SkipTableGroups = FontTableGroups.AdvancedLayout,
                AlignCompositePoints = align
            }) ?? throw new InvalidDataException("Font failed to load.");
        Typeface disabled = Load(false);
        Typeface enabled = Load(true);
        if (enabled.GlyphCount != disabled.GlyphCount ||
            enabled.GetGlyphIndex('A') != disabled.GetGlyphIndex('A'))
            throw new InvalidDataException("Alignment mode changed the typeface metadata.");
        Console.WriteLine($"\n{Path.GetFileName(path)} ({bytes.Length} bytes)");
        Measure("load/TrueType/alignment-disabled", 100, () => Load(false));
        Measure("load/TrueType/alignment-enabled", 100, () => Load(true));
        GC.KeepAlive(disabled);
        GC.KeepAlive(enabled);
    }
    return;
}
if (sourceRetention)
{
    foreach (string path in paths)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Typeface Load(bool retain) => new OpenFontReader().ReadWithOptions(new MemoryStream(bytes),
            new FontReadOptions { RetainOriginalFontData = retain })
            ?? throw new InvalidDataException("Font failed to load.");
        Typeface retained = Load(true);
        Typeface omitted = Load(false);
        if (retained.GetOriginalFontData()?.Length != bytes.Length ||
            omitted.GetOriginalFontData() is not null ||
            retained.GlyphCount != omitted.GlyphCount ||
            retained.GetGlyphIndex('A') != omitted.GetGlyphIndex('A'))
            throw new InvalidDataException("Source-retention option changed the typeface or retained-data contract.");

        Console.WriteLine($"\n{Path.GetFileName(path)} ({bytes.Length} source bytes, {retained.GlyphCount} glyphs)");
        Measure("load/source-retained", 30, () => Load(true));
        Measure("load/source-not-retained", 30, () => Load(false));
        MeasureRetained("source-retained", () => Load(true));
        MeasureRetained("source-not-retained", () => Load(false));
        GC.KeepAlive(retained);
        GC.KeepAlive(omitted);
    }
    return;
}
if (shapingScaling)
{
    const string plainUnit = "AVATAR To WAR VARY 123 ";
    const string ligatureUnit = "ffiffiffiffiffiffiffiff";
    int[] lengths = [88, 1056, 4224, 8448, 32768];
    var scalingGposOptions = new ShapingOptions { EnableGposPositioning = true };
    var scalingNoGposOptions = new ShapingOptions { EnableGposPositioning = false };
    Console.WriteLine($"Runtime: {Environment.Version}; OS: {Environment.OSVersion}");
    Console.WriteLine("Scaling measurements use five-batch medians; no-GPOS retains legacy kern processing.");
    foreach (string path in paths.Take(2))
    {
        byte[] bytes = File.ReadAllBytes(path);
        Typeface face = new OpenFontReader().Read(new MemoryStream(bytes))
            ?? throw new InvalidDataException("Font failed to load.");
        Console.WriteLine($"\n{Path.GetFileName(path)} ({bytes.Length} bytes, {face.GlyphCount} glyphs)");
        foreach (int length in lengths)
        {
            int count = Math.Clamp(1_000_000 / length, 10, 1000);
            foreach ((string name, string patternUnit) in new[]
            {
                ("plain", plainUnit),
                ("ligature-heavy", ligatureUnit)
            })
            {
                string scalingText = string.Concat(Enumerable.Repeat(patternUnit,
                    (length + patternUnit.Length - 1) / patternUnit.Length))[..length];
                ShapingResult withGpos = BasicLatinShaper.Shape(face, scalingText, scalingGposOptions);
                ShapingResult withoutGpos = BasicLatinShaper.Shape(face, scalingText, scalingNoGposOptions);
                if (withGpos.GlyphIds.Length == 0 ||
                    withGpos.GlyphIds.Length != withGpos.Advances.Length ||
                    withoutGpos.GlyphIds.Length != withoutGpos.Advances.Length ||
                    !withGpos.GlyphIds.SequenceEqual(withoutGpos.GlyphIds))
                    throw new InvalidDataException("GPOS changed shaped glyph IDs or returned inconsistent arrays.");

                Measure($"shape/{name}/{length}/gpos", count,
                    () => BasicLatinShaper.Shape(face, scalingText, scalingGposOptions));
                Measure($"shape/{name}/{length}/no-gpos", count,
                    () => BasicLatinShaper.Shape(face, scalingText, scalingNoGposOptions));
            }
        }
        GC.KeepAlive(face);
    }
    return;
}
const string unit = "office affinity AV To ";
string text = string.Concat(Enumerable.Repeat(unit, 4));
var options = new ShapingOptions { EnableGposPositioning = true };
var noGposOptions = new ShapingOptions { EnableGposPositioning = false };
Console.WriteLine($"Runtime: {Environment.Version}; OS: {Environment.OSVersion}; {text.Length} characters");
Console.WriteLine("Median (min..max) of five batches; managed bytes are per operation on the calling thread.");
foreach (string path in paths)
{
    byte[] bytes = File.ReadAllBytes(path);
    Typeface Load() => new OpenFontReader().Read(new MemoryStream(bytes))
        ?? throw new InvalidDataException("Font failed to load.");
    Typeface LoadBuffered() => new OpenFontReader().Read(new BufferedStream(new MemoryStream(bytes)))
        ?? throw new InvalidDataException("Font failed to load.");
    Typeface LoadWithoutAdvancedLayout() => new OpenFontReader().ReadWithOptions(
        new MemoryStream(bytes),
        new FontReadOptions { SkipTableGroups = FontTableGroups.AdvancedLayout })
        ?? throw new InvalidDataException("Font failed to load.");
    var face = Load();
    var bufferedFace = LoadBuffered();
    if (bufferedFace.GlyphCount != face.GlyphCount ||
        bufferedFace.GetGlyphIndex('A') != face.GetGlyphIndex('A'))
        throw new InvalidDataException("Buffered-stream load changed the typeface.");
    var shaped = BasicLatinShaper.Shape(face, text, options);
    if (shaped.GlyphIds.Length == 0 || shaped.Advances.Length != shaped.GlyphIds.Length)
        throw new InvalidDataException("Unexpected shaping result.");
    var glyphs = text.Select(c => face.GetGlyphIndex(c)).ToHashSet();
    var subset = FontSubsetter.Subset(face, glyphs, true);
    if (subset.FontData.Length == 0)
        throw new InvalidDataException("Unexpected empty subset.");
    Console.WriteLine($"\n{Path.GetFileName(path)} ({bytes.Length} bytes, {face.GlyphCount} glyphs)");
    Measure("load/full", 30, () => Load());
    Measure("load/buffered-memory-stream", 30, () => LoadBuffered());
    Measure("load/no-advanced-layout", 30, () => LoadWithoutAdvancedLayout());
    Measure("shape", 1000, () => BasicLatinShaper.Shape(face, text, options));
    Measure("shape/no-gpos", 1000, () => BasicLatinShaper.Shape(face, text, noGposOptions));
    if (longShaping)
    {
        const string ligatureUnit = "ffiffiffiffiffiffiffiff";
        const string plainUnit = "AVATAR To WAR VARY 123 ";
        string ligatures = string.Concat(Enumerable.Repeat(ligatureUnit, (32768 + ligatureUnit.Length - 1) / ligatureUnit.Length))[..32768];
        string plain = string.Concat(Enumerable.Repeat(plainUnit, (32768 + plainUnit.Length - 1) / plainUnit.Length))[..32768];
        Measure("shape/long-ligatures", 5, () => BasicLatinShaper.Shape(face, ligatures, options));
        Measure("shape/long-ligatures/no-gpos", 5, () => BasicLatinShaper.Shape(face, ligatures, noGposOptions));
        Measure("shape/long-plain", 5, () => BasicLatinShaper.Shape(face, plain, options));
        Measure("shape/long-plain/no-gpos", 5, () => BasicLatinShaper.Shape(face, plain, noGposOptions));
    }
    Measure("subset", 30, () => FontSubsetter.Subset(face, glyphs, true));

    MeasureRetained("full", Load);
    MeasureRetained("no-advanced-layout", LoadWithoutAdvancedLayout);
    GC.KeepAlive(face);
    GC.KeepAlive(bufferedFace);
    GC.KeepAlive(shaped);
    GC.KeepAlive(subset);
}

if (woff2Loading)
{
    Woff2DefaultBrotliDecompressFunc.DecompressHandler = (compressed, output) =>
    {
        using var brotli = new BrotliStream(new MemoryStream(compressed), CompressionMode.Decompress);
        brotli.CopyTo(output);
        return true;
    };
    byte[] bytes = File.ReadAllBytes(Path.Combine(fonts, "WOFF2", "Roboto-Regular.woff2"));
    Typeface LoadWoff2() => new OpenFontReader().Read(new MemoryStream(bytes))
        ?? throw new InvalidDataException("WOFF2 failed to load.");
    var face = LoadWoff2();
    if (!bytes.AsSpan().SequenceEqual(face.GetOriginalFontData()) || face.GetGlyphIndex('A') == 0)
        throw new InvalidDataException("Unexpected WOFF2 loading result.");
    Console.WriteLine($"\nRoboto-Regular.woff2 ({bytes.Length} bytes, {face.GlyphCount} glyphs)");
    Measure("load/woff2", 30, () => LoadWoff2());
}

static void MeasureRetained(string name, Func<Typeface> load)
{
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    long before = GC.GetTotalMemory(true);
    var loaded = Enumerable.Range(0, 10).Select(_ => load()).ToArray();
    long after = GC.GetTotalMemory(true);
    Console.WriteLine($"retained/{name}: {(after - before) / 10} managed bytes after GC");
    GC.KeepAlive(loaded);
}

static void Measure(string name, int count, Func<object> work)
{
    for (int i = 0; i < 20; i++) GC.KeepAlive(work());
    var times = new double[5];
    var allocations = new double[5];
    for (int round = 0; round < times.Length; round++)
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        long start = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < count; i++) GC.KeepAlive(work());
        watch.Stop();
        times[round] = watch.Elapsed.TotalMilliseconds / count;
        allocations[round] = (GC.GetAllocatedBytesForCurrentThread() - start) / (double)count;
    }
    Array.Sort(times);
    Array.Sort(allocations);
    Console.WriteLine($"{name}: {times[2]:F4} ms ({times[0]:F4}..{times[^1]:F4}), {allocations[2]:F0} managed bytes/op");
}
