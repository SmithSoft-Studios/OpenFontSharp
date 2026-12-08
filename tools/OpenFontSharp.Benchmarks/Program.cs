using System.Diagnostics;
using System.Globalization;
using OpenFontSharp;
using OpenFontSharp.Shaping;
using OpenFontSharp.Subsetting;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string root = args.Length == 0 ? Directory.GetCurrentDirectory() : Path.GetFullPath(args[0]);
bool longShaping = args.Length > 1 && args[1] == "--long-shaping";
string fonts = Path.Combine(root, "src", "OpenFontSharp.Tests", "Resources", "Fonts");
string[] paths =
[
    Path.Combine(fonts, "TTF", "Roboto", "Roboto-Regular.ttf"),
    Path.Combine(fonts, "TTF", "Shantell_Sans", "static", "ShantellSans-Regular.ttf"),
    Path.Combine(fonts, "OTF", "great-vibes", "GreatVibes-Regular.otf")
];
const string unit = "office affinity AV To ";
string text = string.Concat(Enumerable.Repeat(unit, 4));
var options = new ShapingOptions { EnableGposPositioning = true };
Console.WriteLine($"Runtime: {Environment.Version}; OS: {Environment.OSVersion}; {text.Length} characters");
Console.WriteLine("Median (min..max) of five batches; managed bytes are per operation on the calling thread.");
foreach (string path in paths)
{
    byte[] bytes = File.ReadAllBytes(path);
    Typeface Load() => new OpenFontReader().Read(new MemoryStream(bytes))
        ?? throw new InvalidDataException("Font failed to load.");
    Typeface LoadWithoutAdvancedLayout() => new OpenFontReader().ReadWithOptions(
        new MemoryStream(bytes),
        new FontReadOptions { SkipTableGroups = FontTableGroups.AdvancedLayout })
        ?? throw new InvalidDataException("Font failed to load.");
    var face = Load();
    var shaped = BasicLatinShaper.Shape(face, text, options);
    if (shaped.GlyphIds.Length == 0 || shaped.Advances.Length != shaped.GlyphIds.Length)
        throw new InvalidDataException("Unexpected shaping result.");
    var glyphs = text.Select(c => face.GetGlyphIndex(c)).ToHashSet();
    var subset = FontSubsetter.Subset(face, glyphs, true);
    if (subset.FontData.Length == 0)
        throw new InvalidDataException("Unexpected empty subset.");
    Console.WriteLine($"\n{Path.GetFileName(path)} ({bytes.Length} bytes, {face.GlyphCount} glyphs)");
    Measure("load/full", 30, () => Load());
    Measure("load/no-advanced-layout", 30, () => LoadWithoutAdvancedLayout());
    Measure("shape", 1000, () => BasicLatinShaper.Shape(face, text, options));
    if (longShaping)
    {
        const string ligatureUnit = "ffiffiffiffiffiffiffiff";
        const string plainUnit = "AVATAR To WAR VARY 123 ";
        string ligatures = string.Concat(Enumerable.Repeat(ligatureUnit, (32768 + ligatureUnit.Length - 1) / ligatureUnit.Length))[..32768];
        string plain = string.Concat(Enumerable.Repeat(plainUnit, (32768 + plainUnit.Length - 1) / plainUnit.Length))[..32768];
        Measure("shape/long-ligatures", 5, () => BasicLatinShaper.Shape(face, ligatures, options));
        Measure("shape/long-plain", 5, () => BasicLatinShaper.Shape(face, plain, options));
    }
    Measure("subset", 30, () => FontSubsetter.Subset(face, glyphs, true));

    MeasureRetained("full", Load);
    MeasureRetained("no-advanced-layout", LoadWithoutAdvancedLayout);
    GC.KeepAlive(face);
    GC.KeepAlive(shaped);
    GC.KeepAlive(subset);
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
