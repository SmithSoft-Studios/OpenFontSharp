using System.Diagnostics;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using OpenFontSharp;
using OpenFontSharp.Subsetting;
using OpenFontSharp.WebFont;

if (args.Length > 0 && args[0] == "worker")
    return Worker.Run(args);
return await Supervisor.Run(args);

internal static class Worker
{
    private const int MaxInput = 2 * 1024 * 1024;
    private static readonly HashSet<ushort> Glyphs = [0, 1, 2, 3];

    internal static int Run(string[] args)
    {
        if (args.Length != 5)
            return 2;
        string target = args[1], path = args[2], mutation = args[3];
        if (target.StartsWith("control-", StringComparison.Ordinal))
        {
            const string limitPath = "/sys/fs/cgroup/memory.max";
            if (Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") != "true" ||
                !File.Exists(limitPath) ||
                !long.TryParse(File.ReadAllText(limitPath).Trim(), out long limit) ||
                limit > 256L * 1024 * 1024)
            {
                Console.Error.WriteLine("Isolation controls require a cgroup-v2 container limited to 256 MiB or less.");
                return 2;
            }
        }
        if (target == "control-timeout")
            Thread.Sleep(Timeout.Infinite);
        if (target == "control-crash")
            Environment.FailFast("Fuzz smoke crash control");
        if (target == "control-memory")
        {
            while (true)
            {
                IntPtr memory = NativeMemoryControl.Allocate(8 * 1024 * 1024);
                if (memory == IntPtr.Zero)
                    throw new OutOfMemoryException("Native allocation failed before container OOM.");
                for (int offset = 0; offset < 8 * 1024 * 1024; offset += 4096)
                    Marshal.WriteByte(memory, offset, 1);
            }
        }
        bool baseline = mutation == "original";
        bool operationStarted = false;
        try
        {
            if (new FileInfo(path).Length > MaxInput)
                throw new InvalidOperationException("Seed exceeds input budget.");
            byte[] data = File.ReadAllBytes(path);
            Console.WriteLine($"seed={Convert.ToHexString(SHA256.HashData(data))} target={target} mutation={mutation} configuration={args[4]} runtime={Environment.Version}");
            data = Mutate(data, mutation);
            Woff2DefaultBrotliDecompressFunc.DecompressHandler = (input, output) =>
            {
                using var stream = new BrotliStream(new MemoryStream(input), CompressionMode.Decompress);
                stream.CopyTo(output);
                return true;
            };
            WoffDefaultZlibDecompressFunc.DecompressHandler = (input, output) =>
            {
                using var stream = new ZLibStream(new MemoryStream(input), CompressionMode.Decompress);
                stream.ReadExactly(output);
                return true;
            };
            operationStarted = true;
            switch (target)
            {
                case "read":
                case "read-aligned":
                case "read-cff-evaluate":
                    var parsed = new OpenFontReader().ReadWithOptions(new MemoryStream(data),
                        new FontReadOptions { AlignCompositePoints = target == "read-aligned" });
                    if (baseline && parsed is null)
                        throw new InvalidOperationException("Reader returned no typeface for valid seed.");
                    if (target == "read-cff-evaluate" && parsed is not null)
                        parsed.UpdateAllCffGlyphBounds();
                    break;
                case "subset":
                    _ = FontSubsetter.Subset(data, Glyphs, includeUnicodeCmap: true);
                    break;
                case "typeface-subset":
                    var face = new OpenFontReader().Read(new MemoryStream(data));
                    if (face is null)
                    {
                        if (baseline)
                            throw new InvalidOperationException("Reader returned no typeface for valid seed.");
                        break;
                    }
                    _ = FontSubsetter.Subset(face, Glyphs, includeUnicodeCmap: true);
                    break;
                case "woff2":
                    _ = Woff2Converter.ToSfnt(data);
                    break;
                case "variable":
                    _ = FontSubsetter.Subset(data, Glyphs,
                        new Dictionary<string, float> { ["wght"] = 700 });
                    break;
                default:
                    throw new ArgumentException("Unknown target.");
            }
            Console.WriteLine("accepted");
            return 0;
        }
        catch (Exception ex) when (operationStarted && IsExpected(ex, baseline))
        {
            Console.WriteLine($"rejected {ex.GetType().FullName}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"unexpected {ex}");
            return 1;
        }
    }

    internal static bool IsExpected(Exception ex, bool baseline) =>
        !baseline && ex is InvalidDataException or NotSupportedException or OpenFontNotSupportedException;

    internal static byte[] Mutate(byte[] source, string mutation)
    {
        byte[] data = (byte[])source.Clone();
        return mutation switch
        {
            "original" => data,
            "truncate-half" => data[..(data.Length / 2)],
            "truncate-tail" => data[..^1],
            "flip-header" => Flip(data, 0),
            "flip-middle" => Flip(data, data.Length / 2),
            "sfnt-offset-overflow" => SetOffset(data, "glyf"),
            "sfnt-length-overflow" => SetLength(data, "glyf"),
            "gvar-offset-overflow" => SetOffset(data, "gvar"),
            "composite-cycle" => CompositeCycle(data),
            _ => throw new ArgumentException("Unknown mutation.")
        };
    }

    private static byte[] SetOffset(byte[] data, string tag)
    {
        int record = TableRecord(data, tag);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(record + 8), uint.MaxValue);
        return data;
    }

    private static byte[] SetLength(byte[] data, string tag)
    {
        int record = TableRecord(data, tag);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(record + 12), uint.MaxValue);
        return data;
    }

    private static int TableRecord(byte[] data, string tag)
    {
        int count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4, 2));
        for (int i = 0; i < count; i++)
        {
            int record = checked(12 + i * 16);
            if (System.Text.Encoding.ASCII.GetString(data.AsSpan(record, 4)) == tag)
                return record;
        }
        throw new InvalidDataException($"Seed has no {tag} table.");
    }

    private static int TableOffset(byte[] data, string tag) =>
        checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(TableRecord(data, tag) + 8)));

    private static byte[] CompositeCycle(byte[] data)
    {
        const ushort glyph = 30;
        int head = TableOffset(data, "head");
        int loca = TableOffset(data, "loca");
        bool longLoca = BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(head + 50)) == 1;
        int offset = longLoca
            ? checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(loca + glyph * 4)))
            : BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(loca + glyph * 2)) * 2;
        int position = checked(TableOffset(data, "glyf") + offset);
        if (BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(position)) >= 0)
            throw new InvalidDataException("Control glyph is not composite.");
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position + 12), glyph);
        return data;
    }

    private static byte[] Flip(byte[] data, int index)
    {
        data[index] ^= 0x80;
        return data;
    }
}

internal static partial class NativeMemoryControl
{
    [LibraryImport("libc", EntryPoint = "malloc")]
    internal static partial IntPtr Allocate(nuint size);
}

internal static class Supervisor
{
    internal static bool MemoryControlDetected(bool dockerOomKilled, int exitCode) =>
        dockerOomKilled || exitCode == 137;

    private const string Image = "mcr.microsoft.com/dotnet/runtime:10.0";
    private const int TimeoutSeconds = 20;
    private static readonly string[] Mutations = ["original", "truncate-half", "truncate-tail", "flip-header", "flip-middle"];
    private static readonly (string Target, string Seed)[] Targets =
    [
        ("read", "TTF/Roboto/Roboto-Regular.ttf"),
        ("read-aligned", "TTF/Roboto/Roboto-Regular.ttf"),
        ("subset", "TTF/Roboto/Roboto-Regular.ttf"),
        ("typeface-subset", "TTF/Roboto/Roboto-Regular.ttf"),
        ("read", "WOFF/Roboto-Regular.woff"),
        ("subset", "WOFF/Roboto-Regular.woff"),
        ("read", "WOFF2/Roboto-Regular.woff2"),
        ("subset", "WOFF2/Roboto-Regular.woff2"),
        ("woff2", "WOFF2/Roboto-Regular.woff2"),
        ("read", "OTF/great-vibes/GreatVibes-Regular.otf"),
        ("read-cff-evaluate", "OTF/great-vibes/GreatVibes-Regular.otf"),
        ("subset", "OTF/great-vibes/GreatVibes-Regular.otf"),
        ("variable", "TTF/Shantell_Sans/ShantellSans-VariableFont_BNCE,INFM,SPAC,wght.ttf")
    ];

    internal static async Task<int> Run(string[] args)
    {
        bool selfTest = args.Length == 2 && args[0] == "--self-test";
        bool singleCase = args.Length == 5 && args[0] == "--case";
        string? path = selfTest ? args[1] : singleCase ? args[4] : args.Length == 1 ? args[0] : null;
        if (path is null || !Directory.Exists(path))
        {
            Console.Error.WriteLine("Usage: OpenFontSharp.FuzzSmoke [--self-test] <fonts> OR --case <target> <seed> <mutation> <fonts>");
            return 2;
        }
        string seeds = Path.GetFullPath(path);
        string app = Path.GetFullPath(AppContext.BaseDirectory);
        if (seeds.Contains(',') || app.Contains(','))
        {
            Console.Error.WriteLine("Docker bind-mount paths cannot contain commas.");
            return 2;
        }
        string configuration =
#if DEBUG
            "Debug";
#else
            "Release";
#endif
        var image = await Docker(10, "image", "inspect", "--format", "{{.Id}}", Image);
        string imageId = image.Output.Trim();
        if (image.ExitCode != 0 || !imageId.StartsWith("sha256:", StringComparison.Ordinal) ||
            imageId.Length != 71 || !imageId[7..].All(Uri.IsHexDigit))
        {
            Console.Error.WriteLine($"Docker runtime image unavailable: {image.Output}");
            return 2;
        }
        Console.WriteLine($"image={image.Output.Trim()} configuration={configuration}");
        if (selfTest)
        {
            var timeout = await RunCase(app, seeds, imageId, "control-timeout", Targets[0].Seed, "original", configuration, 3, "256m");
            if (timeout.InfrastructureFailure)
                return 1;
            var crash = await RunCase(app, seeds, imageId, "control-crash", Targets[0].Seed, "original", configuration, 20, "256m");
            if (crash.InfrastructureFailure)
                return 1;
            var memory = await RunCase(app, seeds, imageId, "control-memory", Targets[0].Seed, "original", configuration, 20, "256m");
            Console.WriteLine($"timeout={timeout}; crash={crash}; memory={memory}");
            bool passed = timeout.TimedOut && !timeout.Oom && !timeout.InfrastructureFailure &&
                          !crash.TimedOut && !crash.Oom && crash.ExitCode is 134 or 139 && !crash.InfrastructureFailure &&
                          !memory.TimedOut && memory.Oom && !memory.InfrastructureFailure;
            Console.WriteLine(passed ? "Isolation controls passed." : "Isolation controls failed.");
            return passed ? 0 : 1;
        }
        if (singleCase)
        {
            var selected = Targets.FirstOrDefault(x => x.Target == args[1] && x.Seed == args[2]);
            if (selected == default || !MutationsFor(selected.Target, selected.Seed).Contains(args[3]))
            {
                Console.Error.WriteLine("Unknown target, seed or mutation.");
                return 2;
            }
            var result = await RunCase(app, seeds, imageId, selected.Target, selected.Seed, args[3], configuration, TimeoutSeconds, "1g");
            return result.TimedOut || result.Oom || result.InfrastructureFailure || result.ExitCode != 0 ? 1 : 0;
        }
        int failures = 0;
        foreach (var (target, seed) in Targets)
        {
            foreach (string mutation in MutationsFor(target, seed))
            {
                Console.WriteLine($"CASE {target} {seed} {mutation}");
                var result = await RunCase(app, seeds, imageId, target, seed, mutation, configuration, TimeoutSeconds, "1g");
                if (result.TimedOut || result.Oom || result.InfrastructureFailure || result.ExitCode != 0)
                {
                    failures++;
                    if (result.InfrastructureFailure)
                    {
                        Console.Error.WriteLine("Infrastructure failure; stopping campaign.");
                        return 1;
                    }
                    if (mutation == "original")
                    {
                        Console.Error.WriteLine("Baseline failed; skipping mutations for this target.");
                        break;
                    }
                }
            }
        }
        Console.WriteLine($"Campaign finished: {failures} findings.");
        return failures == 0 ? 0 : 1;
    }

    private static IEnumerable<string> MutationsFor(string target, string seed)
    {
        var mutations = Mutations.AsEnumerable();
        if (seed == Targets[0].Seed)
            mutations = mutations.Concat(["sfnt-offset-overflow", "sfnt-length-overflow", "composite-cycle"]);
        if (target == "variable")
            mutations = mutations.Concat(["gvar-offset-overflow"]);
        return mutations;
    }

    private readonly record struct CaseResult(int ExitCode, bool TimedOut, bool Oom, bool InfrastructureFailure);

    private static async Task<CaseResult> RunCase(string app, string seeds, string imageId, string target, string seed, string mutation, string configuration, int timeout, string memoryLimit)
    {
        string name = "openfontsharp-fuzz-" + Guid.NewGuid().ToString("N");
        var create = await Docker(30, "create", "--pull", "never", "--network", "none", "--read-only",
            "--name", name, "--memory", memoryLimit, "--memory-swap", memoryLimit, "--pids-limit", "64", "--cpus", "1",
            "--ulimit", "core=0",
            "--cap-drop", "ALL", "--security-opt", "no-new-privileges",
            "--mount", $"type=bind,source={app},target=/app,readonly",
            "--mount", $"type=bind,source={seeds},target=/seeds,readonly",
            imageId, "dotnet", "/app/OpenFontSharp.FuzzSmoke.dll", "worker", target, "/seeds/" + seed, mutation, configuration);
        string id = create.Output.Trim();
        if (create.ExitCode != 0 || id.Length != 64 || !id.All(Uri.IsHexDigit))
        {
            Console.Error.WriteLine($"Container creation failed; inspect container name {name} if creation timed out: {create.Output}");
            return new(1, create.TimedOut, false, true);
        }
        CaseResult result;
        try
        {
            var run = await Docker(timeout, "start", "-a", id);
            Console.Write(run.Output);
            if (run.TimedOut)
                Console.Error.WriteLine("TIMEOUT");
            var inspect = await Docker(10, "inspect", "--format", "{{.State.OOMKilled}} {{.State.ExitCode}}", id);
            if (inspect.ExitCode != 0)
                Console.Error.WriteLine($"Container inspection failed: {inspect.Output}");
            string[] state = inspect.Output.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool valid = inspect.ExitCode == 0 && state.Length == 2 &&
                         (state[0] == "true" || state[0] == "false") && int.TryParse(state[1], out _);
            bool dockerOom = valid && state[0] == "true";
            int exit = valid ? int.Parse(state[1]) : run.ExitCode;
            bool oom = valid && MemoryControlDetected(dockerOom, exit);
            result = new(exit, run.TimedOut, oom, !valid || (!run.TimedOut && run.ExitCode != exit));
            if (oom)
                Console.Error.WriteLine(dockerOom ? "CONTAINER OOM" : "CONTAINER SIGKILL");
            if (result.TimedOut || result.Oom || result.InfrastructureFailure || result.ExitCode != 0)
                Console.Error.WriteLine($"CASE FAILURE {result}");
        }
        finally
        {
            var cleanup = await Docker(20, "rm", "-f", id);
            if (cleanup.ExitCode != 0)
                throw new InvalidOperationException($"Container cleanup failed for {id}: {cleanup.Output}");
        }
        return result;
    }

    private static async Task<(int ExitCode, bool TimedOut, string Output)> Docker(int timeout, params string[] arguments)
    {
        var info = new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start Docker.");
        Task<string> stdout = ReadBounded(process.StandardOutput);
        Task<string> stderr = ReadBounded(process.StandardError);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
        bool timedOut = false;
        try { await process.WaitForExitAsync(cancellation.Token); }
        catch (OperationCanceledException)
        {
            timedOut = true;
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
        return (process.ExitCode, timedOut, (await stdout) + (await stderr));
    }

    private static async Task<string> ReadBounded(StreamReader reader)
    {
        const int limit = 64 * 1024;
        var buffer = new char[4096];
        var output = new System.Text.StringBuilder();
        bool truncated = false;
        int read;
        while ((read = await reader.ReadAsync(buffer)) > 0)
        {
            int keep = Math.Min(read, limit - output.Length);
            if (keep > 0)
                output.Append(buffer, 0, keep);
            truncated |= keep < read;
        }
        if (truncated)
            output.Append("\n[output truncated]\n");
        return output.ToString();
    }
}
