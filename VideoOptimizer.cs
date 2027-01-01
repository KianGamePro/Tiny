using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tiny;

public enum VideoCodec { H264 = 0, Hevc = 1, Av1 = 2 }

/// <summary>How much time the encoder may spend. Slower presets make smaller files at the same quality.</summary>
public enum VideoSpeed { Fast = 0, Balanced = 1, Thorough = 2 }

/// <summary>Constant-quality targets. Lower CRF = better quality and a bigger file.</summary>
public enum VideoQuality { NearLossless = 0, High = 1, Balanced = 2, Small = 3 }

public sealed record VideoResult(string Path, long SourceSize, long NewSize, double? Ssim, string Summary);

/// <summary>
/// Optional, lossy video optimization with ffmpeg using constant-quality (CRF) encoding. Resolution and frame rate
/// are kept, audio is copied when possible, and the result is only used if it is clearly smaller, the duration
/// matches and (when it can be measured) the picture is close to the original.
/// </summary>
public static class VideoOptimizer
{
    static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".3gp", ".mpg", ".mpeg", ".ts", ".m2ts", ".flv" };

    public static bool IsVideo(string path) => Extensions.Contains(Path.GetExtension(path));
    public static bool IsAvailable => TinyTools.Has("ffmpeg", "ffprobe");

    /// <summary>The smallest saving worth keeping a lossy re-encode for.</summary>
    public const double MinimumSaving = 0.10;

    /// <summary>x264 / x265 / SVT-AV1 CRF values chosen so the same level looks about the same across codecs.</summary>
    public static int Crf(VideoCodec codec, VideoQuality quality) => codec switch
    {
        VideoCodec.H264 => quality switch { VideoQuality.NearLossless => 16, VideoQuality.High => 18, VideoQuality.Balanced => 21, _ => 24 },
        VideoCodec.Hevc => quality switch { VideoQuality.NearLossless => 19, VideoQuality.High => 22, VideoQuality.Balanced => 25, _ => 28 },
        _ => quality switch { VideoQuality.NearLossless => 24, VideoQuality.High => 27, VideoQuality.Balanced => 31, _ => 35 },
    };

    static string X264Preset(VideoSpeed s) => s switch { VideoSpeed.Fast => "veryfast", VideoSpeed.Balanced => "medium", _ => "slow" };
    static string X265Preset(VideoSpeed s) => s switch { VideoSpeed.Fast => "veryfast", VideoSpeed.Balanced => "fast", _ => "medium" };
    static string Av1Preset(VideoSpeed s) => s switch { VideoSpeed.Fast => "10", VideoSpeed.Balanced => "8", _ => "6" };

    sealed record Probe(string VideoCodec, string? AudioCodec, double Duration, bool HasVideo);

    /// <returns>The re-encoded file inside <paramref name="staging"/>, or null if it was skipped or not worth it.</returns>
    public static VideoResult? TryOptimize(string source, string staging, VideoOptions options,
        IProgress<double>? progress, CancellationToken ct)
    {
        var ffmpeg = TinyTools.Find("ffmpeg");
        var ffprobe = TinyTools.Find("ffprobe");
        if (ffmpeg is null || ffprobe is null) return null;

        var probe = ProbeFile(ffprobe, source, staging, ct);
        if (probe is null || !probe.HasVideo || probe.Duration <= 0) return null;

        // Re-encoding into a codec that is not better than the source usually makes files bigger.
        var src = probe.VideoCodec.ToLowerInvariant();
        if (src == "av1" && options.Codec != VideoCodec.Av1) return null;
        if (src is "hevc" or "h265" && options.Codec == VideoCodec.H264) return null;

        var sourceExt = Path.GetExtension(source).ToLowerInvariant();
        var keepMkv = sourceExt is ".mkv" or ".webm";
        var outExt = keepMkv ? ".mkv" : ".mp4";
        var rawOut = Path.Combine(staging, "video" + outExt);
        if (File.Exists(rawOut)) File.Delete(rawOut);

        // Graphics card (optional): only used if ffmpeg has the encoder and a quick test encode works on this PC.
        var gpu = options.UseGpu ? FindGpuEncoder(options.Codec, ct) : null;
        string? gpuNote = options.UseGpu && gpu is null ? "no graphics-card encoder found, used the processor" : null;

        var total = probe.Duration;
        int RunEncode(GpuEncoder? encoder)
        {
            if (File.Exists(rawOut)) File.Delete(rawOut);
            var args = BuildEncodeArgs(source, rawOut, options, probe.AudioCodec, keepMkv, encoder);
            return ToolRunner.Run(ffmpeg, args, staging, ct, out _, onStdoutLine: line =>
            {
                if (progress is null) return;
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                    long.TryParse(line.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) && us > 0)
                    progress.Report(Math.Clamp(us / 1_000_000.0 / total, 0, 0.97));
            });
        }

        var exit = RunEncode(gpu);
        if ((exit != 0 || !File.Exists(rawOut)) && gpu is not null)
        {
            // The card or driver refused this video: do it on the processor instead of failing.
            gpuNote = $"{gpu.Vendor} could not encode this video, used the processor";
            gpu = null;
            exit = RunEncode(null);
        }
        if (exit != 0 || !File.Exists(rawOut))
        {
            try { File.Delete(rawOut); } catch { }
            return null;
        }

        var sourceSize = new FileInfo(source).Length;
        var newSize = new FileInfo(rawOut).Length;
        if (newSize > sourceSize * (1 - MinimumSaving)) { File.Delete(rawOut); return null; }

        var check = ProbeFile(ffprobe, rawOut, staging, ct);
        if (check is null || !check.HasVideo || Math.Abs(check.Duration - probe.Duration) > Math.Max(0.5, probe.Duration * 0.01))
        {
            File.Delete(rawOut);
            return null;
        }

        var ssim = MeasureSsim(ffmpeg, source, rawOut, staging, probe.Duration, ct);

        // Give the result the original's name (new extension) so restoring it feels natural.
        var finalPath = Path.Combine(staging, Path.GetFileNameWithoutExtension(source) + outExt);
        if (!string.Equals(finalPath, rawOut, StringComparison.OrdinalIgnoreCase)) File.Move(rawOut, finalPath, true);

        var saved = 100.0 * (sourceSize - newSize) / sourceSize;
        var crf = Crf(options.Codec, options.Quality);
        var how = gpu is not null ? $"{options.Codec} on {gpu.Vendor}, quality {crf}" : $"{options.Codec} CRF {crf}";
        var summary = $"{how}, {saved:0.#}% smaller" + (ssim is { } s ? $", similarity {s:0.000} (1.000 = identical)" : "") +
                      (gpuNote is not null ? $" ({gpuNote})" : "");
        progress?.Report(1);
        return new VideoResult(finalPath, sourceSize, newSize, ssim, summary);
    }

    // ---- encoder arguments (software and graphics card) ----

    static string NvencPreset(VideoSpeed s) => s switch { VideoSpeed.Fast => "p3", VideoSpeed.Balanced => "p5", _ => "p7" };
    static string QsvPreset(VideoSpeed s) => s switch { VideoSpeed.Fast => "fast", VideoSpeed.Balanced => "medium", _ => "slow" };
    static string AmfQuality(VideoSpeed s) => s switch { VideoSpeed.Fast => "speed", VideoSpeed.Balanced => "balanced", _ => "quality" };

    /// <summary>The complete ffmpeg command line for one encode (exposed for tests).</summary>
    internal static List<string> BuildEncodeArgs(string source, string output, VideoOptions options, string? audioCodec,
        bool keepMkv, GpuEncoder? gpu)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-v", "error" };
        if (gpu is not null) args.AddRange(["-hwaccel", "auto"]);     // decode on the card too when it can
        args.AddRange(["-i", source]);
        if (keepMkv) { args.AddRange(["-map", "0", "-c:s", "copy"]); }
        else { args.AddRange(["-map", "0:v:0", "-map", "0:a?", "-sn", "-dn"]); }
        args.AddRange(["-map_metadata", "0"]);

        var q = Crf(options.Codec, options.Quality).ToString(CultureInfo.InvariantCulture);
        if (gpu is not null)
        {
            args.AddRange(["-c:v", gpu.Encoder]);
            if (gpu.Encoder.EndsWith("_nvenc", StringComparison.Ordinal))
                args.AddRange(["-preset", NvencPreset(options.Speed), "-tune", "hq", "-rc", "vbr", "-cq", q, "-b:v", "0"]);
            else if (gpu.Encoder.EndsWith("_qsv", StringComparison.Ordinal))
                args.AddRange(["-preset", QsvPreset(options.Speed), "-global_quality", q]);
            else   // AMD AMF: constant quantizer
            {
                args.AddRange(["-quality", AmfQuality(options.Speed), "-rc", "cqp", "-qp_i", q, "-qp_p", q]);
                if (options.Codec == VideoCodec.H264) args.AddRange(["-qp_b", q]);
            }
            if (options.Codec == VideoCodec.Hevc && !keepMkv) args.AddRange(["-tag:v", "hvc1"]);
        }
        else
        {
            switch (options.Codec)
            {
                case VideoCodec.H264: args.AddRange(["-c:v", "libx264", "-preset", X264Preset(options.Speed), "-crf", q]); break;
                case VideoCodec.Hevc:
                    args.AddRange(["-c:v", "libx265", "-preset", X265Preset(options.Speed), "-crf", q, "-x265-params", "log-level=error"]);
                    if (!keepMkv) args.AddRange(["-tag:v", "hvc1"]);
                    break;
                default: args.AddRange(["-c:v", "libsvtav1", "-preset", Av1Preset(options.Speed), "-crf", q]); break;
            }
        }

        var audio = audioCodec?.ToLowerInvariant();
        var copyAudio = keepMkv || audio is null or "aac" or "mp3" or "ac3" or "eac3" or "alac";
        if (copyAudio) args.AddRange(["-c:a", "copy"]);
        else args.AddRange(["-c:a", "aac", "-b:a", "192k"]);
        if (!keepMkv) args.AddRange(["-movflags", "+faststart"]);

        args.AddRange(["-progress", "pipe:1", "-nostats", output]);
        return args;
    }

    // ---- graphics card detection ----

    static readonly (string Vendor, string Suffix)[] GpuVendors =
    {
        ("NVIDIA NVENC", "nvenc"), ("Intel Quick Sync", "qsv"), ("AMD AMF", "amf"),
    };
    static readonly Dictionary<(string, VideoCodec), GpuReport> GpuCache = new();

    public static string GpuEncoderName(VideoCodec codec, string suffix) =>
        (codec switch { VideoCodec.H264 => "h264_", VideoCodec.Hevc => "hevc_", _ => "av1_" }) + suffix;

    /// <summary>What was tried for one vendor, and why it does or does not work.</summary>
    public sealed record GpuProbe(string Vendor, string Encoder, bool InFfmpeg, bool Works, string Reason);

    /// <summary>The outcome of checking the graphics card for one codec.</summary>
    public sealed record GpuReport(GpuEncoder? Found, IReadOnlyList<GpuProbe> Probes, string FfmpegPath, string FfmpegVersion, VideoCodec Codec)
    {
        /// <summary>Plain-language status for the Advanced page.</summary>
        public string Explain()
        {
            if (Found is not null) return $"Ready: {Found.Vendor} will be used for {Codec}.";

            var present = Probes.Where(p => p.InFfmpeg).ToList();
            if (present.Count == 0)
                return $"This ffmpeg has no NVIDIA, Intel or AMD encoder for {Codec}. Use a full build of ffmpeg (for example: winget install \"FFmpeg (Essentials Build)\"). The processor will be used.";

            var lines = present.Select(p => $"{p.Vendor}: {p.Reason}").ToList();
            var text = $"No usable graphics-card encoder for {Codec}; the processor will be used.\n" + string.Join("\n", lines);
            if (present.Any(p => p.Reason.Contains("driver is older than this ffmpeg needs", StringComparison.Ordinal)))
                text += "\nFix: update your NVIDIA driver, or pick an ffmpeg built for an older NVENC API (for example a BtbN ffmpeg 8.x build) with \"Choose ffmpeg…\".";
            return text;
        }
    }

    /// <summary>Turns ffmpeg's error text for a failed test encode into a sentence a person can act on.</summary>
    internal static string ExplainGpuFailure(string output)
    {
        output ??= "";
        var api = Regex.Match(output, @"Driver does not support the required nvenc API version\.\s*Required:\s*([\d.]+)\s*Found:\s*([\d.]+)");
        if (api.Success)
        {
            var min = Regex.Match(output, @"minimum required Nvidia driver for nvenc is ([\d.]+)");
            return $"your NVIDIA driver is older than this ffmpeg needs (it wants NVENC API {api.Groups[1].Value}, the driver offers {api.Groups[2].Value}" +
                   (min.Success ? $"; driver {min.Groups[1].Value} or newer is required" : "") + ").";
        }
        if (Regex.IsMatch(output, @"Cannot load (nvcuda|libcuda|nvEncodeAPI)", RegexOptions.IgnoreCase))
            return "no NVIDIA driver was found.";
        if (Regex.IsMatch(output, @"No capable devices found|unsupported device|OpenEncodeSessionEx failed", RegexOptions.IgnoreCase))
            return "no NVIDIA graphics card that can encode video was found.";
        if (output.Contains("doesn't support required NVENC features", StringComparison.OrdinalIgnoreCase))
            return "the graphics card does not support the features this encoder needs.";
        if (Regex.IsMatch(output, @"amfrt|Failed to initialize AMF|AMF.*(fail|not found)", RegexOptions.IgnoreCase))
            return "no AMD driver with AMF was found.";
        if (Regex.IsMatch(output, @"MFX|libvpl|Quick ?Sync|qsv", RegexOptions.IgnoreCase))
            return "no Intel graphics with Quick Sync was found.";

        var last = output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        return last is null ? "the test encode failed without a message." : "the test encode failed: " + (last.Length > 140 ? last[..140] + "…" : last);
    }

    public static string FfmpegVersionLine(CancellationToken ct = default)
    {
        var ffmpeg = TinyTools.Find("ffmpeg");
        if (ffmpeg is null) return "";
        try
        {
            ToolRunner.Run(ffmpeg, ["-hide_banner", "-version"], Path.GetTempPath(), ct, out var text, TimeSpan.FromSeconds(20));
            return text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        }
        catch (OperationCanceledException) { throw; }
        catch { return ""; }
    }

    /// <summary>Forget earlier answers (used by the "Test again" button).</summary>
    public static void ClearGpuCache() { lock (GpuCache) GpuCache.Clear(); }

    /// <summary>
    /// Checks every vendor's encoder for <paramref name="codec"/>: is it in this ffmpeg, and does a short test encode work
    /// on this PC? The answer is remembered for this run and written to %LOCALAPPDATA%\Tiny\gpu-check.log.
    /// </summary>
    public static GpuReport CheckGpu(VideoCodec codec, CancellationToken ct = default)
    {
        var ffmpeg = TinyTools.Find("ffmpeg");
        if (ffmpeg is null) return new GpuReport(null, [], "", "", codec);
        lock (GpuCache)
            if (GpuCache.TryGetValue((ffmpeg, codec), out var known)) return known;

        var probes = new List<GpuProbe>();
        GpuEncoder? found = null;
        var log = new System.Text.StringBuilder();
        var version = FfmpegVersionLine(ct);
        log.AppendLine($"{DateTime.Now:s}  ffmpeg: {ffmpeg}");
        log.AppendLine($"  {version}");
        try
        {
            var work = Path.GetTempPath();
            ToolRunner.Run(ffmpeg, ["-hide_banner", "-encoders"], work, ct, out var listing, TimeSpan.FromSeconds(30));
            foreach (var (vendor, suffix) in GpuVendors)
            {
                var name = GpuEncoderName(codec, suffix);
                if (!Regex.IsMatch(listing, @"\b" + Regex.Escape(name) + @"\b"))
                {
                    probes.Add(new GpuProbe(vendor, name, false, false, "not in this ffmpeg build."));
                    continue;
                }
                if (found is not null) { probes.Add(new GpuProbe(vendor, name, true, false, "not needed (another encoder works).")); continue; }
                try
                {
                    var exit = ToolRunner.Run(ffmpeg,
                        ["-hide_banner", "-nostdin", "-v", "error", "-f", "lavfi", "-i", "color=c=black:s=640x360:r=25:d=0.5",
                         "-frames:v", "5", "-c:v", name, "-f", "null", "-"],
                        work, ct, out var output, TimeSpan.FromSeconds(30));
                    log.AppendLine($"  test encode {name}: exit {exit}");
                    if (exit == 0)
                    {
                        found = new GpuEncoder(vendor, name);
                        probes.Add(new GpuProbe(vendor, name, true, true, "works."));
                    }
                    else
                    {
                        log.AppendLine("    " + output.Trim().Replace("\n", "\n    "));
                        probes.Add(new GpuProbe(vendor, name, true, false, ExplainGpuFailure(output)));
                    }
                }
                catch (TimeoutException)
                {
                    log.AppendLine($"  test encode {name}: timed out");
                    probes.Add(new GpuProbe(vendor, name, true, false, "the test encode took too long."));
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { log.AppendLine("  check failed: " + ex.Message); }

        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tiny");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "gpu-check.log"), log.ToString() + Environment.NewLine);
        }
        catch { }

        var report = new GpuReport(found, probes, ffmpeg, version, codec);
        lock (GpuCache) GpuCache[(ffmpeg, codec)] = report;
        return report;
    }

    /// <summary>The first graphics-card encoder that works on this PC (see <see cref="CheckGpu"/>), or null.</summary>
    public static GpuEncoder? FindGpuEncoder(VideoCodec codec, CancellationToken ct = default) => CheckGpu(codec, ct).Found;

    static Probe? ProbeFile(string ffprobe, string path, string workDir, CancellationToken ct)
    {
        try
        {
            var exit = ToolRunner.Run(ffprobe, ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", path],
                workDir, ct, out var json, TimeSpan.FromMinutes(2));
            if (exit != 0) return null;
            // stderr noise can precede the JSON; keep from the first brace.
            var start = json.IndexOf('{');
            if (start < 0) return null;
            using var doc = JsonDocument.Parse(json[start..]);
            string? videoCodec = null, audioCodec = null;
            if (doc.RootElement.TryGetProperty("streams", out var streams))
                foreach (var s in streams.EnumerateArray())
                {
                    var type = s.TryGetProperty("codec_type", out var t) ? t.GetString() : null;
                    var name = s.TryGetProperty("codec_name", out var n) ? n.GetString() : null;
                    if (type == "video" && videoCodec is null && s.TryGetProperty("disposition", out var d) &&
                        d.TryGetProperty("attached_pic", out var ap) && ap.GetInt32() == 1) continue;   // cover art
                    if (type == "video" && videoCodec is null) videoCodec = name;
                    if (type == "audio" && audioCodec is null) audioCodec = name;
                }
            double duration = 0;
            if (doc.RootElement.TryGetProperty("format", out var f) && f.TryGetProperty("duration", out var du))
                double.TryParse(du.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out duration);
            return new Probe(videoCodec ?? "", audioCodec, duration, videoCodec is not null);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    /// <summary>Structural similarity of a 10 second sample from the middle. Informational only.</summary>
    static double? MeasureSsim(string ffmpeg, string original, string encoded, string workDir, double duration, CancellationToken ct)
    {
        try
        {
            var length = Math.Min(10.0, duration);
            var start = Math.Max(0, duration / 2 - length / 2);
            var s = start.ToString("0.###", CultureInfo.InvariantCulture);
            var l = length.ToString("0.###", CultureInfo.InvariantCulture);
            var exit = ToolRunner.Run(ffmpeg,
                ["-hide_banner", "-nostdin", "-v", "info", "-ss", s, "-t", l, "-i", encoded, "-ss", s, "-t", l, "-i", original,
                 "-an", "-lavfi", "[0:v:0][1:v:0]ssim", "-f", "null", "-"],
                workDir, ct, out var output, TimeSpan.FromMinutes(10));
            if (exit != 0) return null;
            var m = Regex.Match(output, @"SSIM .*?All:([0-9.]+)");
            return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }
}

public sealed record VideoOptions(VideoCodec Codec, VideoQuality Quality, VideoSpeed Speed = VideoSpeed.Fast, bool UseGpu = false);

/// <summary>A graphics-card video encoder that ffmpeg has and that was proven to work on this PC.</summary>
public sealed record GpuEncoder(string Vendor, string Encoder);
