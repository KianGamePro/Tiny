using Windows.Graphics.Imaging;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace Tiny;

/// <summary>What happened when a file was packed.</summary>
public sealed record PackOutcome(TinyPackResult Result, bool VideoReencoded, string? VideoSummary,
    bool LegacyOptimized, long OriginalSize, long ArchiveSize)
{
    /// <summary>True when restoring does not give back exactly the original file's content.</summary>
    public bool ChangesContent => VideoReencoded || LegacyOptimized;

    /// <summary>True when restoring gives back the identical bytes (the common, fully lossless case).</summary>
    public bool Identical => !ChangesContent && !Result.Flags.HasFlag(TinyFlags.NotByteIdentical);
}

/// <summary>
/// Creates the archive: lossless by default (with the content-aware steps from format v3), plus optional
/// lossy video optimization (ffmpeg, constant quality) and the older built-in lossy optimizer.
/// </summary>
public static class TinyCompression
{
    static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm", ".3gp" };

    public static async Task<PackOutcome> PackAsync(string source, string destination, TinySettings settings,
        byte[]? thumbnail, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var originalSize = new FileInfo(source).Length;
        var staging = Path.Combine(TinyFile.TempRoot, "compress-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            // The lossy variants record where they came from, so the archive can say what restoring gives back.
            TinyPackOptions Lossy() => settings.ToPackOptions(thumbnail) with
            {
                Lossy = true,
                OriginalName = Path.GetFileName(source),
                OriginalSize = originalSize,
                OriginalModifiedUtc = File.GetLastWriteTimeUtc(source),
                JpegLossless = false, PngPixelLossless = false, WavToFlac = false,
            };

            // 1) Smart video: constant-quality re-encode with ffmpeg (only when it is clearly smaller).
            if (settings.SmartVideo && VideoOptimizer.IsVideo(source) && VideoOptimizer.IsAvailable)
            {
                var video = await Task.Run(() => VideoOptimizer.TryOptimize(source, staging,
                    new VideoOptions(settings.VideoCodec, settings.VideoQuality, settings.VideoSpeed, settings.UseGpu), progress, ct), ct);
                if (video is not null)
                {
                    var archive = Path.Combine(staging, "video.tiny");
                    var packed = TinyFile.Pack(video.Path, archive, Lossy(), ct);
                    File.Move(archive, destination, true);
                    return new PackOutcome(packed, true, video.Summary, false, originalSize, new FileInfo(destination).Length);
                }
            }

            // 2) Lossless archive (JPEG/WAV/PNG steps and the general-purpose codec).
            var regularArchive = Path.Combine(staging, "regular.tiny");
            var result = TinyFile.Pack(source, regularArchive, settings.ToPackOptions(thumbnail, progress), ct);

            // 3) The older built-in lossy optimizer (Windows imaging/transcoding), if switched on.
            if (settings.OptimizeMedia)
            {
                var optimized = await TryOptimizeAsync(source, staging, settings.MediaQuality, ct);
                if (optimized is not null)
                {
                    var optimizedArchive = Path.Combine(staging, "optimized.tiny");
                    var packed = TinyFile.Pack(optimized, optimizedArchive, Lossy(), ct);
                    if (new FileInfo(optimizedArchive).Length < new FileInfo(regularArchive).Length)
                    {
                        File.Move(optimizedArchive, destination, true);
                        return new PackOutcome(packed, false, null, true, originalSize, new FileInfo(destination).Length);
                    }
                }
            }

            File.Move(regularArchive, destination, true);
            return new PackOutcome(result, false, null, false, originalSize, new FileInfo(destination).Length);
        }
        finally
        {
            try { Directory.Delete(staging, true); } catch { }
        }
    }

    /// <summary>One plain-language line for the result, shown in the app window.</summary>
    public static string Summarize(PackOutcome o, string archiveName, bool includeSizes)
    {
        var saved = o.OriginalSize == 0 ? 0 : 100.0 * (o.OriginalSize - o.ArchiveSize) / o.OriginalSize;
        var size = saved >= 0 ? $"{saved:0.#}% smaller" : "stored";
        var text = includeSizes
            ? $"{archiveName}: {FormatSize(o.OriginalSize)} → {FormatSize(o.ArchiveSize)} ({size})"
            : $"{archiveName} · {size}";
        if (o.VideoReencoded) text += $". Video re-encoded ({o.VideoSummary}). Restoring gives this smaller video, not the original file";
        else if (o.LegacyOptimized) text += ". Media was re-encoded; restoring gives a lower-quality version";
        else if (o.Result.Note is { Length: > 0 } note) text += ". " + char.ToUpperInvariant(note[0]) + note[1..];
        return text;
    }

    public static string FormatSize(long b) =>
        b >= 1 << 30 ? $"{b / 1073741824.0:0.##} GB" : b >= 1 << 20 ? $"{b / 1048576.0:0.##} MB" : b >= 1 << 10 ? $"{b / 1024.0:0.#} KB" : $"{b} B";

    static async Task<string?> TryOptimizeAsync(string source, string staging, int quality, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var ext = Path.GetExtension(source);
            if (ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
                return await OptimizeJpegAsync(source, staging, quality, ct);
            if (VideoExtensions.Contains(ext))
                return await OptimizeVideoAsync(source, staging, quality, ct);
            return null;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    static async Task<string?> OptimizeJpegAsync(string source, string staging, int quality, CancellationToken ct)
    {
        var input = await StorageFile.GetFileFromPathAsync(source);
        using var inputStream = await input.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(inputStream);
        if (decoder.FrameCount != 1) return null;

        var outputPath = Path.Combine(staging, Path.GetFileName(source));
        var folder = await StorageFolder.GetFolderFromPathAsync(staging);
        var output = await folder.CreateFileAsync(Path.GetFileName(outputPath), CreationCollisionOption.ReplaceExisting);
        using var outputStream = await output.OpenAsync(FileAccessMode.ReadWrite);
        var encoderOptions = new BitmapPropertySet
        {
            { "ImageQuality", new BitmapTypedValue(Math.Clamp(quality, 40, 90) / 100f, Windows.Foundation.PropertyType.Single) }
        };
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, outputStream, encoderOptions);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        ct.ThrowIfCancellationRequested();
        return outputPath;
    }

    static async Task<string?> OptimizeVideoAsync(string source, string staging, int quality, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var input = await StorageFile.GetFileFromPathAsync(source);
        var sourceProfile = await MediaEncodingProfile.CreateFromFileAsync(input);
        if (sourceProfile.Video is null || sourceProfile.Video.Width == 0 || sourceProfile.Video.Height == 0)
            return null;

        var width = (double)sourceProfile.Video.Width;
        var height = (double)sourceProfile.Video.Height;
        var scale = Math.Min(1.0, Math.Min(1280.0 / width, 720.0 / height));
        uint targetWidth = EvenDimension(width * scale);
        uint targetHeight = EvenDimension(height * scale);
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
        profile.Video.Width = targetWidth;
        profile.Video.Height = targetHeight;
        profile.Video.Bitrate = Math.Clamp((uint)(sourceProfile.Video.Bitrate * Math.Clamp(quality, 40, 90) / 72.0), 300_000u, 3_000_000u);

        var outputPath = Path.Combine(staging, Path.GetFileNameWithoutExtension(source) + ".mp4");
        if (File.Exists(outputPath)) File.Delete(outputPath);
        var folder = await StorageFolder.GetFolderFromPathAsync(staging);
        var output = await folder.CreateFileAsync(Path.GetFileName(outputPath), CreationCollisionOption.ReplaceExisting);
        var transcoder = new MediaTranscoder();
        var prepared = await transcoder.PrepareFileTranscodeAsync(input, output, profile);
        if (!prepared.CanTranscode)
        {
            try { await output.DeleteAsync(); } catch { }
            return null;
        }
        await prepared.TranscodeAsync();
        ct.ThrowIfCancellationRequested();
        return outputPath;
    }

    static uint EvenDimension(double value)
    {
        var rounded = (uint)Math.Max(2, Math.Round(value / 2) * 2);
        return rounded;
    }
}
