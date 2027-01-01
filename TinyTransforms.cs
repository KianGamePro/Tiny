using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Tiny;

/// <summary>Finds the helper programs Tiny uses (shipped in &lt;app&gt;\Tools, or found on PATH).</summary>
public static class TinyTools
{
    /// <summary>Extra folder searched first (used by tests).</summary>
    public static string? OverrideDirectory { get; set; }

    /// <summary>Folder with the ffmpeg and ffprobe the user chose in Advanced (searched first for those two programs).</summary>
    public static string? FfmpegDirectory { get; set; }

    public static string? Find(string name)
    {
        var file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        var dirs = new List<string>();
        if (OverrideDirectory is not null) dirs.Add(OverrideDirectory);
        if (FfmpegDirectory is not null && name is "ffmpeg" or "ffprobe") dirs.Add(FfmpegDirectory);
        dirs.Add(Path.Combine(AppContext.BaseDirectory, "Tools"));
        // The winget ffmpeg goes before PATH, so an older or cut-down ffmpeg from another program doesn't win.
        if (OperatingSystem.IsWindows() && name is "ffmpeg" or "ffprobe") dirs.AddRange(WinGetFfmpegDirectories());
        // This process's PATH can be out of date, so also read the current user and system PATH (empty off Windows).
        foreach (var target in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH", target) ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        foreach (var dir in dirs)
        {
            try
            {
                var candidate = Path.Combine(dir.Trim().Trim('"'), file);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }

    static IEnumerable<string> WinGetFfmpegDirectories()
    {
        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet");
        yield return Path.Combine(winget, "Links");
        string[] found = [];
        try
        {
            found = Directory.GetDirectories(Path.Combine(winget, "Packages"), "Gyan.FFmpeg*")
                .SelectMany(package => Directory.GetDirectories(package))
                .Select(version => Path.Combine(version, "bin"))
                .OrderByDescending(Directory.GetLastWriteTimeUtc)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        foreach (var dir in found) yield return dir;
    }

    public static bool Has(params string[] names) => names.All(n => Find(n) is not null);
}

internal static class ToolRunner
{
    /// <summary>Runs a program, returns its exit code and the combined output. Kills it on cancel or timeout.</summary>
    public static int Run(string exe, IEnumerable<string> args, string workDir, CancellationToken ct,
        out string output, TimeSpan? timeout = null, Action<string>? onStdoutLine = null)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start " + exe);
        var text = new StringBuilder();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            if (onStdoutLine is not null) onStdoutLine(e.Data);
            else lock (text) text.AppendLine(e.Data);
        };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (text) text.AppendLine(e.Data); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var registration = ct.Register(() => { try { process.Kill(true); } catch { } });
        var limit = (int)Math.Min(int.MaxValue, (timeout ?? TimeSpan.FromHours(6)).TotalMilliseconds);
        if (!process.WaitForExit(limit))
        {
            try { process.Kill(true); } catch { }
            throw new TimeoutException(Path.GetFileName(exe) + " took too long.");
        }
        process.WaitForExit();   // lets the async readers finish
        ct.ThrowIfCancellationRequested();
        output = text.ToString();
        return process.ExitCode;
    }
}

internal sealed class TransformPlan : IDisposable
{
    public required TinyTransform Transform { get; init; }
    public required string WorkDir { get; init; }
    public required string PayloadPath { get; init; }
    public string? RestoredName { get; init; }
    public required long RestoredSize { get; init; }
    public required byte[] Sha256 { get; init; }
    public TinyFlags Flags { get; init; }
    public void Dispose() { try { Directory.Delete(WorkDir, true); } catch { } }
}

/// <summary>
/// Content-aware steps that make some file types much smaller than a general-purpose codec can, using
/// well-known open tools: JPEG XL (libjxl) for JPEG/PNG and FLAC for WAV. Every step is checked by restoring
/// the file right away; if the result is not what was expected, Tiny silently falls back to plain compression.
/// </summary>
internal static class TinyTransforms
{
    enum Kind { Other, Jpeg, Png, Wav }

    static Kind Sniff(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> h = stackalloc byte[12];
            if (fs.Read(h) < 12) return Kind.Other;
            if (h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return Kind.Jpeg;
            if (h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47 && h[4] == 0x0D && h[5] == 0x0A && h[6] == 0x1A && h[7] == 0x0A) return Kind.Png;
            if (h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F' && h[8] == 'W' && h[9] == 'A' && h[10] == 'V' && h[11] == 'E') return Kind.Wav;
        }
        catch { }
        return Kind.Other;
    }

    public static string Describe(TinyTransform t) => t switch
    {
        TinyTransform.JpegToJxl => "JPEG repacked losslessly (JPEG XL); restores the identical file",
        TinyTransform.PngToJxl => "PNG repacked losslessly (JPEG XL); restores identical pixels",
        TinyTransform.WavToFlac => "WAV repacked losslessly (FLAC); restores the identical file",
        TinyTransform.ExeFilter => "program code filtered for better compression; restores the identical file",
        _ => "",
    };

    static string Ext(TinyTransform t) => t switch { TinyTransform.JpegToJxl => ".jpg", TinyTransform.PngToJxl => ".png", _ => ".wav" };
    static string PackedExt(TinyTransform t) => t == TinyTransform.WavToFlac ? ".flac" : ".jxl";

    /// <summary>True for x86/x64 Windows programs (.exe, .dll, .sys...) of a size where trying the code filter is cheap.</summary>
    public static bool IsFilterCandidate(string path, long size)
    {
        if (size < 32 * 1024 || size > 192L * 1024 * 1024) return false;
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> dos = stackalloc byte[64];
            if (fs.Read(dos) < 64 || dos[0] != 'M' || dos[1] != 'Z') return false;
            var pe = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(dos[0x3C..]);
            if (pe < 64 || pe > fs.Length - 6) return false;
            fs.Position = pe;
            Span<byte> h = stackalloc byte[6];
            if (fs.Read(h) < 6 || h[0] != 'P' || h[1] != 'E' || h[2] != 0 || h[3] != 0) return false;
            var machine = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(h[4..]);
            return machine is 0x014C or 0x8664;                  // x86 or x64
        }
        catch { return false; }
    }

    /// <summary>Returns a ready-to-store plan, or null when no transform applies or it did not pay off.</summary>
    public static TransformPlan? TryPlan(string source, long size, TinyPackOptions o, CancellationToken ct)
    {
        if (size < 2048) return null;
        var t = Sniff(source) switch
        {
            Kind.Jpeg when o.JpegLossless => TinyTransform.JpegToJxl,
            Kind.Png when o.PngPixelLossless => TinyTransform.PngToJxl,
            Kind.Wav when o.WavToFlac => TinyTransform.WavToFlac,
            _ => TinyTransform.None,
        };
        if (t == TinyTransform.None) return null;
        if (!(t == TinyTransform.WavToFlac ? TinyTools.Has("flac") : TinyTools.Has("cjxl", "djxl"))) return null;

        var work = Path.Combine(TinyFile.TempRoot, "xform-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var plan = Encode(t, source, size, work, o, ct);
            if (plan is null) { try { Directory.Delete(work, true); } catch { } }
            return plan;
        }
        catch
        {
            try { Directory.Delete(work, true); } catch { }
            if (ct.IsCancellationRequested) throw;
            return null;
        }
    }

    static TransformPlan? Encode(TinyTransform t, string source, long size, string work, TinyPackOptions o, CancellationToken ct)
    {
        // Short ASCII names inside a private folder: the tools never see unusual paths.
        var input = "in" + Ext(t);
        var packed = "out" + PackedExt(t);
        var restored = "restored" + Ext(t);
        File.Copy(source, Path.Combine(work, input));
        var effort = Math.Clamp(o.ImageEffort, 1, 9).ToString();

        string tool = t == TinyTransform.WavToFlac ? "flac" : "cjxl";
        var exe = TinyTools.Find(tool)!;
        var encodeArgs = t switch
        {
            TinyTransform.JpegToJxl => new[] { input, packed, "--lossless_jpeg=1", "--effort=" + effort, "--quiet" },
            TinyTransform.PngToJxl => new[] { input, packed, "-d", "0", "--effort=" + effort, "--quiet" },
            _ => new[] { "-8", "-V", "--keep-foreign-metadata", "-f", "-s", "-o", packed, input },
        };
        if (ToolRunner.Run(exe, encodeArgs, work, ct, out _) != 0) return null;

        var packedPath = Path.Combine(work, packed);
        if (!File.Exists(packedPath)) return null;
        var packedSize = new FileInfo(packedPath).Length;
        if (packedSize >= size * 0.97) return null;                       // not worth it

        // Restore immediately, exactly as the unpack step will, and compare.
        var decodeTool = t == TinyTransform.WavToFlac ? "flac" : "djxl";
        var decodeExe = TinyTools.Find(decodeTool)!;
        var decodeArgs = t == TinyTransform.WavToFlac
            ? new[] { "-d", "--keep-foreign-metadata", "-f", "-s", "-o", restored, packed }
            : new[] { packed, restored, "--quiet" };
        if (ToolRunner.Run(decodeExe, decodeArgs, work, ct, out _) != 0) return null;

        var restoredPath = Path.Combine(work, restored);
        if (!File.Exists(restoredPath)) return null;
        var sourceHash = Sha256Of(Path.Combine(work, input));
        var restoredHash = Sha256Of(restoredPath);
        var identical = restoredHash.AsSpan().SequenceEqual(sourceHash);

        if (t != TinyTransform.PngToJxl && !identical) return null;       // JPEG and WAV must come back byte for byte

        try { File.Delete(Path.Combine(work, input)); } catch { }
        var restoredSize = new FileInfo(restoredPath).Length;
        try { File.Delete(restoredPath); } catch { }

        return new TransformPlan
        {
            Transform = t,
            WorkDir = work,
            PayloadPath = packedPath,
            RestoredSize = restoredSize,
            Sha256 = restoredHash,
            Flags = identical ? TinyFlags.None : TinyFlags.NotByteIdentical,
        };
    }

    /// <summary>Turns the stored payload back into the original file at <paramref name="target"/>.</summary>
    public static void Restore(TinyTransform t, string payloadFile, string target, string work, CancellationToken ct)
    {
        var tool = t == TinyTransform.WavToFlac ? "flac" : "djxl";
        var exe = TinyTools.Find(tool)
                  ?? throw new FileNotFoundException($"Restoring this file needs {tool}, which was not found. Reinstall Tiny (it ships in the Tools folder).");
        var packed = "p" + PackedExt(t);
        var restored = "r" + Ext(t);
        File.Move(payloadFile, Path.Combine(work, packed), true);

        var args = t == TinyTransform.WavToFlac
            ? new[] { "-d", "--keep-foreign-metadata", "-f", "-s", "-o", restored, packed }
            : new[] { packed, restored, "--quiet" };
        var exit = ToolRunner.Run(exe, args, work, ct, out var output);
        var produced = Path.Combine(work, restored);
        if (exit != 0 || !File.Exists(produced))
            throw new InvalidDataException($"{tool} could not restore the file. {output}".Trim());
        File.Move(produced, target, true);
    }

    static byte[] Sha256Of(string path)
    {
        using var fs = File.OpenRead(path);
        return SHA256.HashData(fs);
    }
}
