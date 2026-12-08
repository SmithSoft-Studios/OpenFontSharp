using System.IO.Compression;
using OpenFontSharp;
using OpenFontSharp.Subsetting;
using OpenFontSharp.WebFont;
using SharpFuzz;

internal static class Program
{
    private const int MaxInputBytes = 1024 * 1024;
    private static readonly HashSet<ushort> Glyphs = [0, 1, 2, 3];
    private static readonly HashSet<string> Targets =
        ["read", "subset", "typeface-subset", "woff2", "variable"];

    private static int Main(string[] args)
    {
        ConfigureDecompressors();

        if (args.Length == 3 && args[0] == "--smoke")
            return RunSmoke(args[1], args[2]);
        if (args.Length == 3 && args[0] == "--replay")
            return Replay(args[1], args[2]);
        if (args.Length != 1 || !Targets.Contains(args[0]))
        {
            Console.Error.WriteLine(
                "Usage: OpenFontSharp.Fuzzing <read|subset|typeface-subset|woff2|variable> " +
                "or --smoke|--replay <target> <font-file>");
            return 2;
        }

        string target = args[0];
        Fuzzer.OutOfProcess.Run(input =>
        {
            byte[]? data = ReadBounded(input);
            if (data is not null)
                _ = ExecuteTarget(target, data);
        });
        return 0;
    }

    private static void ConfigureDecompressors()
    {
        Woff2DefaultBrotliDecompressFunc.DecompressHandler = (input, output) =>
        {
            using var brotli = new BrotliStream(new MemoryStream(input), CompressionMode.Decompress);
            brotli.CopyTo(output);
            return true;
        };
        WoffDefaultZlibDecompressFunc.DecompressHandler = (input, output) =>
        {
            using var zlib = new ZLibStream(new MemoryStream(input), CompressionMode.Decompress);
            zlib.ReadExactly(output);
            return true;
        };
    }

    private static int RunSmoke(string target, string path)
    {
        if (!Targets.Contains(target))
            return 2;

        byte[]? data = ReadFileBounded(path);
        if (data is null || !ExecuteTarget(target, data))
        {
            Console.Error.WriteLine($"Seed was rejected by the '{target}' target: {path}");
            return 1;
        }

        Console.WriteLine($"Seed accepted by the '{target}' target: {Path.GetFileName(path)}");
        return 0;
    }

    private static int Replay(string target, string path)
    {
        if (!Targets.Contains(target))
            return 2;

        byte[]? data = ReadFileBounded(path);
        if (data is null)
        {
            Console.Error.WriteLine($"Input exceeds the {MaxInputBytes}-byte limit: {path}");
            return 2;
        }

        Console.WriteLine(ExecuteTarget(target, data) ? "accepted" : "rejected or not applicable");
        return 0;
    }

    private static byte[]? ReadFileBounded(string path)
    {
        using var stream = File.OpenRead(path);
        return ReadBounded(stream);
    }

    private static byte[]? ReadBounded(Stream input)
    {
        using var copy = new MemoryStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (copy.Length + read > MaxInputBytes)
                return null;
            copy.Write(buffer, 0, read);
        }
        return copy.ToArray();
    }

    private static bool ExecuteTarget(string target, byte[] data)
    {
        try
        {
            switch (target)
            {
                case "read":
                    return new OpenFontReader().Read(new MemoryStream(data)) is not null;
                case "subset":
                    _ = FontSubsetter.Subset(data, Glyphs, includeUnicodeCmap: true);
                    return true;
                case "typeface-subset":
                    var typeface = new OpenFontReader().Read(new MemoryStream(data));
                    if (typeface is null)
                        return false;
                    _ = FontSubsetter.Subset(typeface, Glyphs, includeUnicodeCmap: true);
                    return true;
                case "woff2":
                    _ = Woff2Converter.ToSfnt(data);
                    return true;
                case "variable":
                    try
                    {
                        _ = FontSubsetter.Subset(data, Glyphs,
                            new Dictionary<string, float> { ["wght"] = 700 });
                        return true;
                    }
                    catch (ArgumentException ex) when (ex.ParamName == "requested")
                    {
                        return false;
                    }
                default:
                    throw new ArgumentOutOfRangeException(nameof(target));
            }
        }
        catch (Exception ex) when (
            ex is InvalidDataException or NotSupportedException or OpenFontNotSupportedException)
        {
            return false;
        }
    }
}
