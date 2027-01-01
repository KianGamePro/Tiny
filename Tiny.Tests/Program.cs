using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Tiny;

// Small self-contained test runner: dotnet run --project Tiny.Tests
// Tests that need helper tools (cjxl/djxl, flac, ffmpeg) are skipped when the tools are not installed.
if (args.Length == 3 && args[0] == "--bcj")
{
    // Helper for cross-checking the filter against xz: writes the filtered copy of a file.
    using var inp = File.OpenRead(args[1]); using var outp = File.Create(args[2]);
    using var feed = new X86EncodeReadStream(inp);
    feed.CopyTo(outp);
    return 0;
}

var failures = 0;
var work = Path.Combine(Path.GetTempPath(), "tiny-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(work);
if (args.Length > 0) TinyTools.OverrideDirectory = args[0];

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  - " + detail : "")}");
    if (!ok) failures++;
}
void Skip(string name, string why) => Console.WriteLine($"SKIP  {name}  - {why}");
string P(string n) => Path.Combine(work, n);
byte[] Sha(string path) { using var f = File.OpenRead(path); return SHA256.HashData(f); }
bool SameBytes(string a, string b) => new FileInfo(a).Length == new FileInfo(b).Length && Sha(a).AsSpan().SequenceEqual(Sha(b));
var rng = new Random(1234);
byte[] Random(int n) { var b = new byte[n]; rng.NextBytes(b); return b; }
string Text(int approxBytes)
{
    var words = new[] { "tiny", "format", "archive", "photo", "video", "compress", "restore", "original", "file", "quality" };
    var sb = new StringBuilder();
    while (sb.Length < approxBytes) sb.Append(words[rng.Next(words.Length)]).Append(rng.Next(100) < 10 ? ".\n" : " ");
    return sb.ToString();
}

// ---------- 1. plain codecs, round trips, integrity ----------
foreach (var method in new[] { TinyMethod.Store, TinyMethod.Deflate, TinyMethod.Brotli })
{
    var src = P($"text-{method}.txt");
    File.WriteAllText(src, Text(3_000_000));
    File.SetLastWriteTimeUtc(src, new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc));
    var dest = P($"text-{method}.tiny");
    var r = TinyFile.Pack(src, dest, new TinyPackOptions { Compression = new TinyOptions(method, 9, 22) });
    var restored = TinyFile.UnpackToTemp(dest);
    Check($"round trip, {method}", SameBytes(src, restored), $"{r.SourceSize} -> {r.ArchiveSize}");
    Check($"  keeps modified time, {method}", File.GetLastWriteTimeUtc(restored) == new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc));
    Check($"  Verify true, {method}", TinyFile.Verify(dest));
    if (method == TinyMethod.Brotli) Check("  text actually shrinks (Brotli)", r.ArchiveSize < r.SourceSize / 3);
}

foreach (var size in new[] { 0, 1, 100, 70_000 })
{
    var src = P($"size-{size}.bin"); File.WriteAllBytes(src, Random(size));
    var dest = P($"size-{size}.tiny"); TinyFile.Pack(src, dest, new TinyPackOptions());
    Check($"round trip, {size} random bytes", SameBytes(src, TinyFile.UnpackToTemp(dest)));
}

{   // store-if-larger: incompressible small data must not grow beyond the header
    var src = P("random-small.bin"); File.WriteAllBytes(src, Random(300_000));
    var dest = P("random-small.tiny");
    var r = TinyFile.Pack(src, dest, new TinyPackOptions());
    Check("incompressible data falls back to Store", TinyFile.ReadInfo(dest).Method == TinyMethod.Store && r.ArchiveSize < 300_000 + 200, $"{r.ArchiveSize}");
}

{   // big incompressible file: detected by sampling, stored without running the slow codec
    var src = P("random-big.bin"); File.WriteAllBytes(src, Random(12_000_000));
    var dest = P("random-big.tiny");
    var sw = Stopwatch.StartNew();
    var r = TinyFile.Pack(src, dest, new TinyPackOptions { Compression = new TinyOptions(TinyMethod.Brotli, 11, 24) });
    sw.Stop();
    Check("already-compressed data is detected and stored", TinyFile.ReadInfo(dest).Method == TinyMethod.Store, $"{sw.ElapsedMilliseconds} ms");
    Check("  and restores exactly", SameBytes(src, TinyFile.UnpackToTemp(dest)));
}

{   // damaged archives are caught
    var src = P("damage.txt"); File.WriteAllText(src, Text(500_000));
    var dest = P("damage.tiny"); TinyFile.Pack(src, dest, new TinyPackOptions { Compression = new TinyOptions(TinyMethod.Store, 0, 0) });
    var bytes = File.ReadAllBytes(dest); bytes[^100] ^= 0x55; File.WriteAllBytes(dest, bytes);
    Check("damaged payload fails Verify", !TinyFile.Verify(dest));
    var threw = false;
    try { TinyFile.UnpackToTemp(dest); } catch (InvalidDataException) { threw = true; }
    Check("damaged payload is rejected on restore", threw);
    var junk = P("junk.tiny"); File.WriteAllBytes(junk, Random(500));
    Check("non-tiny file is rejected", !TinyFile.Verify(junk));
    var truncated = P("trunc.tiny"); File.WriteAllBytes(truncated, File.ReadAllBytes(P("text-Brotli.tiny")).AsSpan(0, 40).ToArray());
    Check("truncated header is rejected", !TinyFile.Verify(truncated));
}

// ---------- 2. older versions still open ----------
{
    var payload = Encoding.UTF8.GetBytes(Text(200_000));
    byte[] Brotli(byte[] data) { using var ms = new MemoryStream(); using (var b = new BrotliStream(ms, CompressionLevel.Optimal, true)) b.Write(data); return ms.ToArray(); }
    string Make(int version)
    {
        var path = P($"old-v{version}.tiny");
        using var fs = File.Create(path); using var w = new BinaryWriter(fs, Encoding.UTF8);
        w.Write("TINY"u8.ToArray()); w.Write((byte)version);
        if (version == 2) w.Write((byte)TinyMethod.Brotli);
        w.Write("notes.txt"); w.Write((long)payload.Length); w.Write(0);
        w.Write(Brotli(payload));
        return path;
    }
    foreach (var v in new[] { 1, 2 })
    {
        var archive = Make(v);
        var info = TinyFile.ReadInfo(archive);
        var restored = TinyFile.UnpackToTemp(archive);
        Check($"version {v} archive opens", File.ReadAllBytes(restored).AsSpan().SequenceEqual(payload) && info.RestoredName == "notes.txt" && TinyFile.Verify(archive));
    }
}

// ---------- 3. JPEG / PNG / WAV transforms (need cjxl, djxl, flac) ----------
var samples = Environment.GetEnvironmentVariable("TINY_TEST_SAMPLES") ?? "/tmp/samples";
var jpeg = Path.Combine(samples, "photo.jpg");
if (TinyTools.Has("cjxl", "djxl") && File.Exists(jpeg))
{
    var dest = P("photo.tiny");
    var r = TinyFile.Pack(jpeg, dest, new TinyPackOptions());
    var restored = TinyFile.UnpackToTemp(dest);
    Check("JPEG uses the JPEG XL transform", r.Transform == TinyTransform.JpegToJxl);
    Check("  JPEG archive is smaller", r.ArchiveSize < new FileInfo(jpeg).Length * 0.9, $"{new FileInfo(jpeg).Length} -> {r.ArchiveSize} ({100.0 * (new FileInfo(jpeg).Length - r.ArchiveSize) / new FileInfo(jpeg).Length:0.#}% smaller)");
    Check("  JPEG restores byte for byte", SameBytes(jpeg, restored));
    Check("  Verify true", TinyFile.Verify(dest));
    Check("  restored name unchanged", Path.GetFileName(restored) == "photo.jpg");

    var off = TinyFile.Pack(jpeg, P("photo-off.tiny"), new TinyPackOptions { JpegLossless = false });
    Check("JPEG transform can be switched off", off.Transform == TinyTransform.None);

    // a JPEG with extra data after the end marker is refused by the encoder: must fall back, not fail
    var odd = P("trailing.jpg"); File.WriteAllBytes(odd, File.ReadAllBytes(jpeg).Concat(Random(3000)).ToArray());
    var oddDest = P("trailing.tiny"); TinyFile.Pack(odd, oddDest, new TinyPackOptions());
    Check("odd JPEG still round-trips", SameBytes(odd, TinyFile.UnpackToTemp(oddDest)));

    // not actually a JPEG: ignored by the transform
    var fake = P("fake.jpg"); File.WriteAllBytes(fake, Random(50_000));
    var fakeDest = P("fake.tiny");
    Check("fake .jpg is handled", TinyFile.Pack(fake, fakeDest, new TinyPackOptions()).Transform == TinyTransform.None && SameBytes(fake, TinyFile.UnpackToTemp(fakeDest)));

    var png = Path.Combine(samples, "photo.png");
    if (File.Exists(png))
    {
        var pDest = P("photo-png.tiny");
        var pr = TinyFile.Pack(png, pDest, new TinyPackOptions { PngPixelLossless = true });
        var pRestored = TinyFile.UnpackToTemp(pDest);
        File.Copy(pRestored, P("png-restored.png"), true);
        Check("PNG uses the lossless transform when enabled", pr.Transform == TinyTransform.PngToJxl, $"{new FileInfo(png).Length} -> {pr.ArchiveSize}");
        Check("  PNG is not touched when disabled", TinyFile.Pack(png, P("png-off.tiny"), new TinyPackOptions()).Transform == TinyTransform.None);
        Check("  Verify true", TinyFile.Verify(pDest));
        Console.WriteLine("NOTE  pixel check of the restored PNG is done by the helper script");
    }
}
else Skip("JPEG/PNG transforms", "cjxl/djxl or the sample images were not found");

var wav = Path.Combine(samples, "tone.wav");
if (TinyTools.Has("flac") && File.Exists(wav))
{
    var dest = P("tone.tiny");
    var r = TinyFile.Pack(wav, dest, new TinyPackOptions());
    Check("WAV uses FLAC", r.Transform == TinyTransform.WavToFlac, $"{new FileInfo(wav).Length} -> {r.ArchiveSize}");
    Check("  WAV restores byte for byte", SameBytes(wav, TinyFile.UnpackToTemp(dest)));
    Check("  Verify true", TinyFile.Verify(dest));
}
else Skip("WAV transform", "flac or the sample was not found");

// ---------- 3b. programs (.exe/.dll): x86/x64 code filter ----------
{
    byte[] EncodeWhole(byte[] data)
    {
        var copy = (byte[])data.Clone();
        new X86Filter(true).Process(copy, 0, copy.Length);
        return copy;
    }
    byte[] EncodeChunked(byte[] data)
    {
        using var feed = new X86EncodeReadStream(new MemoryStream(data));
        var result = new MemoryStream(); var buf = new byte[1 + rng.Next(70_000)];
        int n; while ((n = feed.Read(buf, 0, 1 + rng.Next(buf.Length))) > 0) result.Write(buf, 0, n);
        return result.ToArray();
    }
    byte[] DecodeChunked(byte[] data)
    {
        var result = new MemoryStream();
        using (var dec = new X86DecodeWriteStream(result, null))
        {
            for (var pos = 0; pos < data.Length;) { var n = Math.Min(data.Length - pos, 1 + rng.Next(70_000)); dec.Write(data, pos, n); pos += n; }
            dec.Complete();
        }
        return result.ToArray();
    }

    // data with lots of CALL/JMP-looking bytes in awkward arrangements
    var tricky = new byte[400_000];
    for (var i = 0; i < tricky.Length; i++)
        tricky[i] = rng.Next(3) switch { 0 => (byte)(rng.Next(2) == 0 ? 0xE8 : 0xE9), 1 => (byte)(rng.Next(2) == 0 ? 0x00 : 0xFF), _ => (byte)rng.Next(256) };

    var inputs = new List<(string Name, byte[] Data)> { ("random bytes", Random(300_000)), ("E8/E9/00/FF-heavy data", tricky), ("text", Encoding.UTF8.GetBytes(Text(100_000))), ("tiny (3 bytes)", [1, 2, 3]) };
    var exeDir = Path.Combine(samples, "exe");
    if (Directory.Exists(exeDir)) foreach (var f in Directory.GetFiles(exeDir)) inputs.Add((Path.GetFileName(f), File.ReadAllBytes(f)));

    foreach (var (name, data) in inputs)
    {
        var whole = EncodeWhole(data);
        var chunked = EncodeChunked(data);
        Check($"filter: chunked == whole, {name}", whole.AsSpan().SequenceEqual(chunked));
        Check($"filter: round trip, {name}", DecodeChunked(whole).AsSpan().SequenceEqual(data));
    }

    if (Directory.Exists(exeDir))
        foreach (var exe in Directory.GetFiles(exeDir).OrderBy(f => f))
        {
            var name = Path.GetFileName(exe);
            var plain = TinyFile.Pack(exe, P(name + ".plain.tiny"), new TinyPackOptions { ExecutableFilter = false });
            var filtered = TinyFile.Pack(exe, P(name + ".tiny"), new TinyPackOptions());
            var restored = TinyFile.UnpackToTemp(P(name + ".tiny"));
            Check($"program {name}: restores byte for byte", SameBytes(exe, restored) && TinyFile.Verify(P(name + ".tiny")));
            Check($"  program {name}: filter never makes it bigger", filtered.ArchiveSize <= plain.ArchiveSize,
                $"{new FileInfo(exe).Length} -> {plain.ArchiveSize} plain, {filtered.ArchiveSize} with filter ({100.0 * (plain.ArchiveSize - filtered.ArchiveSize) / plain.ArchiveSize:0.#}% smaller, transform {filtered.Transform})");
        }
    else Skip("program samples", "no .exe samples in " + exeDir);

    var notPe = P("notpe.bin"); File.WriteAllBytes(notPe, Random(100_000));
    Check("non-program file does not use the program filter", TinyFile.Pack(notPe, P("notpe.tiny"), new TinyPackOptions()).Transform != TinyTransform.ExeFilter);
}

// ---------- 4. video (needs ffmpeg + ffprobe) ----------
if (VideoOptimizer.IsAvailable)
{
    var ffmpeg = TinyTools.Find("ffmpeg")!;
    var source = P("clip.mp4");
    var gen = ToolRunnerRun(ffmpeg, ["-hide_banner", "-v", "error", "-y",
        "-f", "lavfi", "-i", "testsrc2=size=1280x720:rate=30:duration=6",
        "-f", "lavfi", "-i", "sine=frequency=440:duration=6",
        "-c:v", "libx264", "-crf", "14", "-preset", "veryfast", "-pix_fmt", "yuv420p", "-c:a", "aac", source]);
    if (gen && File.Exists(source))
    {
        var staging = P("staging"); Directory.CreateDirectory(staging);
        foreach (var codec in new[] { VideoCodec.Hevc, VideoCodec.Av1 })
        {
            var sub = Path.Combine(staging, codec.ToString()); Directory.CreateDirectory(sub);
            var result = VideoOptimizer.TryOptimize(source, sub, new VideoOptions(codec, VideoQuality.High), null, default);
            if (result is null) { Skip($"video {codec}", "encoder not available in this ffmpeg or result not smaller"); continue; }
            Check($"video {codec} is clearly smaller", result.NewSize < result.SourceSize * 0.9, result.Summary);
            Check($"  video {codec} similarity is high", result.Ssim is null or > 0.95, $"ssim {result.Ssim}");
            var dest = P($"clip-{codec}.tiny");
            var pr = TinyFile.Pack(result.Path, dest, new TinyPackOptions
            {
                Lossy = true, OriginalName = "clip.mp4", OriginalSize = result.SourceSize,
                Compression = new TinyOptions(TinyMethod.Brotli, 9, 22),
            });
            var info = TinyFile.ReadInfo(dest);
            var restored = TinyFile.UnpackToTemp(dest);
            Check($"  video {codec} archive restores the optimized file", SameBytes(result.Path, restored) && info.Flags.HasFlag(TinyFlags.Lossy) && info.OriginalSize == result.SourceSize);
        }
    }
    else Skip("video", "could not generate a test clip");
}
else Skip("video", "ffmpeg/ffprobe not installed");

bool ToolRunnerRun(string exe, string[] a)
{
    var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
    foreach (var x in a) psi.ArgumentList.Add(x);
    using var p = Process.Start(psi)!; p.StandardError.ReadToEnd(); p.StandardOutput.ReadToEnd(); p.WaitForExit();
    return p.ExitCode == 0;
}

// ---------- 5. graphics-card encoders (the command lines, detection and the fall back to the processor) ----------
{
    var src = "/in.mp4"; var o = "/out.mp4";
    List<string> Args(VideoCodec c, string enc, VideoSpeed sp = VideoSpeed.Balanced, bool mkv = false) =>
        VideoOptimizer.BuildEncodeArgs(src, o, new VideoOptions(c, VideoQuality.High, sp, UseGpu: true), "aac", mkv, new GpuEncoder("test", enc));
    bool Has(List<string> a, params string[] seq)
    {
        for (var i = 0; i + seq.Length <= a.Count; i++) if (a.Skip(i).Take(seq.Length).SequenceEqual(seq)) return true;
        return false;
    }

    var nv = Args(VideoCodec.Hevc, "hevc_nvenc");
    Check("NVENC arguments", Has(nv, "-c:v", "hevc_nvenc") && Has(nv, "-rc", "vbr") && Has(nv, "-cq", "22") && Has(nv, "-b:v", "0") && Has(nv, "-preset", "p5") && Has(nv, "-hwaccel", "auto") && Has(nv, "-tag:v", "hvc1"));
    var qs = Args(VideoCodec.H264, "h264_qsv");
    Check("Quick Sync arguments", Has(qs, "-c:v", "h264_qsv") && Has(qs, "-global_quality", "18") && Has(qs, "-preset", "medium"));
    var am = Args(VideoCodec.Av1, "av1_amf", VideoSpeed.Thorough);
    Check("AMF arguments", Has(am, "-c:v", "av1_amf") && Has(am, "-rc", "cqp") && Has(am, "-qp_i", "27") && Has(am, "-quality", "quality") && !Has(am, "-qp_b", "27"));
    Check("video is mapped before the input is read", nv.IndexOf("-hwaccel") < nv.IndexOf("-i") && nv.IndexOf("-i") < nv.IndexOf("-c:v"));
    var sw = VideoOptimizer.BuildEncodeArgs(src, o, new VideoOptions(VideoCodec.Hevc, VideoQuality.High), "aac", false, null);
    Check("software arguments do not use the card", Has(sw, "-c:v", "libx265") && !sw.Contains("-hwaccel") && Has(sw, "-preset", "veryfast"));
    Check("encoder names", VideoOptimizer.GpuEncoderName(VideoCodec.Av1, "nvenc") == "av1_nvenc" && VideoOptimizer.GpuEncoderName(VideoCodec.H264, "qsv") == "h264_qsv");

    if (VideoOptimizer.IsAvailable && !OperatingSystem.IsWindows())
    {
        var realFfmpeg = TinyTools.Find("ffmpeg")!;
        var clip = P("gpu-test.mp4");
        if (ToolRunnerRun(realFfmpeg, ["-hide_banner", "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=3", "-c:v", "libx264", "-crf", "10", "-preset", "veryfast", "-pix_fmt", "yuv420p", clip]))
        {
            // A machine without a usable card: asking for the GPU must quietly use the processor.
            var none = Path.Combine(P("gpu-none"), "a"); Directory.CreateDirectory(none);
            var r1 = VideoOptimizer.TryOptimize(clip, none, new VideoOptions(VideoCodec.Hevc, VideoQuality.High, VideoSpeed.Fast, UseGpu: true), null, default);
            Check("GPU requested but none usable: falls back to the processor", r1 is not null && r1.Summary.Contains("no graphics-card encoder found"), r1?.Summary ?? "no result");

            // A "card" that passes the test encode but fails the real job: must fall back too.
            var stubDir = P("stub"); Directory.CreateDirectory(stubDir);
            var stub = Path.Combine(stubDir, "ffmpeg");
            File.WriteAllText(stub, "#!/bin/bash\n" +
                "args=\"$*\"\n" +
                "if [[ \"$args\" == *\" -encoders\"* ]]; then echo ' V....D hevc_nvenc  NVIDIA NVENC hevc encoder'; exit 0; fi\n" +
                "if [[ \"$args\" == *hevc_nvenc* ]]; then if [[ \"$args\" == *\"-f null\"* ]]; then exit 0; fi; exit 1; fi\n" +
                $"exec '{realFfmpeg}' \"$@\"\n");
            File.SetUnixFileMode(stub, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            TinyTools.OverrideDirectory = stubDir;
            try
            {
                var found = VideoOptimizer.FindGpuEncoder(VideoCodec.Hevc);
                Check("a working card is detected by the test encode", found is { Encoder: "hevc_nvenc" }, found?.Vendor ?? "none");
                Check("no encoder for a codec the card does not have", VideoOptimizer.FindGpuEncoder(VideoCodec.Av1) is null);
                var failing = Path.Combine(P("gpu-fail"), "a"); Directory.CreateDirectory(failing);
                var r2 = VideoOptimizer.TryOptimize(clip, failing, new VideoOptions(VideoCodec.Hevc, VideoQuality.High, VideoSpeed.Fast, UseGpu: true), null, default);
                Check("card fails the real job: falls back to the processor", r2 is not null && r2.Summary.Contains("could not encode this video, used the processor") && new FileInfo(r2.Path).Length > 0, r2?.Summary ?? "no result");
            }
            finally { TinyTools.OverrideDirectory = args.Length > 0 ? args[0] : null; }
        }
        else Skip("GPU fallback tests", "could not generate a test clip");
    }
    else Skip("GPU fallback tests", "ffmpeg not installed (or not Linux)");
}

// ---------- 6. explaining why a graphics card cannot be used ----------
{
    var api = VideoOptimizer.ExplainGpuFailure("[hevc_nvenc @ 000001] Driver does not support the required nvenc API version. Required: 13.1 Found: 13.0\n[hevc_nvenc @ 000001] The minimum required Nvidia driver for nvenc is 610.0 or newer\nError initializing output stream 0:0");
    Check("NVENC API too new for the driver is explained", api.Contains("older than this ffmpeg needs") && api.Contains("13.1") && api.Contains("13.0") && api.Contains("610"), api);
    Check("missing NVIDIA driver is explained", VideoOptimizer.ExplainGpuFailure("[h264_nvenc @ 0x1] Cannot load nvcuda.dll").Contains("no NVIDIA driver"));
    Check("unsupported card is explained", VideoOptimizer.ExplainGpuFailure("OpenEncodeSessionEx failed: unsupported device (2)").Contains("no NVIDIA graphics card"));
    Check("unknown errors show ffmpeg's own words", VideoOptimizer.ExplainGpuFailure("something odd\nthe real problem").Contains("the real problem"));

    var report = new VideoOptimizer.GpuReport(null,
        [new VideoOptimizer.GpuProbe("NVIDIA NVENC", "hevc_nvenc", true, false, api), new VideoOptimizer.GpuProbe("AMD AMF", "hevc_amf", false, false, "not in this ffmpeg build.")],
        "x", "ffmpeg version test", VideoCodec.Hevc);
    var text = report.Explain();
    Check("the status says what to do about an old driver", text.Contains("NVIDIA NVENC:") && text.Contains("update your NVIDIA driver") && text.Contains("Choose ffmpeg") && !text.Contains("AMD AMF:"), text);
    Check("an ffmpeg without card encoders is explained",
        new VideoOptimizer.GpuReport(null, [new VideoOptimizer.GpuProbe("NVIDIA NVENC", "hevc_nvenc", false, false, "not in this ffmpeg build.")], "x", "", VideoCodec.Hevc).Explain().Contains("no NVIDIA, Intel or AMD encoder"));

    if (VideoOptimizer.IsAvailable && !OperatingSystem.IsWindows())
    {
        // a stand-in ffmpeg whose NVENC refuses the test encode because the driver is too old
        var realFfmpeg = TinyTools.Find("ffmpeg")!;
        var oldDriver = P("old-driver"); Directory.CreateDirectory(oldDriver);
        var stub = Path.Combine(oldDriver, "ffmpeg");
        File.WriteAllText(stub, "#!/bin/bash\n" +
            "args=\"$*\"\n" +
            "if [[ \"$args\" == *\" -encoders\"* ]]; then echo ' V....D hevc_nvenc  NVIDIA NVENC hevc encoder'; exit 0; fi\n" +
            "if [[ \"$args\" == *hevc_nvenc* ]]; then echo '[hevc_nvenc @ 0x1] Driver does not support the required nvenc API version. Required: 13.1 Found: 13.0' >&2; echo '[hevc_nvenc @ 0x1] The minimum required Nvidia driver for nvenc is 610.0 or newer' >&2; exit 1; fi\n" +
            $"exec '{realFfmpeg}' \"$@\"\n");
        File.SetUnixFileMode(stub, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        // the user picks this folder in Advanced: it is used for ffmpeg, but not for other tools
        var previous = TinyTools.FfmpegDirectory;
        TinyTools.FfmpegDirectory = oldDriver;
        try
        {
            Check("the chosen ffmpeg folder is used first", TinyTools.Find("ffmpeg") == stub);
            Check("the chosen folder is not used for other tools", TinyTools.Find("flac") != Path.Combine(oldDriver, "flac"));
            var r = VideoOptimizer.CheckGpu(VideoCodec.Hevc);
            Check("an old driver is reported, not hidden", r.Found is null && r.Probes.Any(p => p.Encoder == "hevc_nvenc" && !p.Works && p.Reason.Contains("older than this ffmpeg needs")),
                string.Join(" | ", r.Probes.Select(p => p.Encoder + ": " + p.Reason)));
            Check("the report names what to fix", r.Explain().Contains("update your NVIDIA driver"));
        }
        finally { TinyTools.FfmpegDirectory = previous; }
    }
}

try { Directory.Delete(work, true); } catch { }
Console.WriteLine(failures == 0 ? "\nAll tests passed." : $"\n{failures} test(s) FAILED.");
return failures == 0 ? 0 : 1;
