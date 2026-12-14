using Windows.Graphics.Imaging;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace Tiny;

/// <summary>Creates a lossless archive by default, with optional lossy photo/video optimization.</summary>
public static class TinyCompression
{
    static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm", ".3gp" };

    /// <returns>True when a smaller optimized media version was used.</returns>
    public static async Task<bool> PackAsync(string source, string destination, TinyOptions options,
        byte[]? thumbnail, bool storeIfLarger, bool optimizeMedia, int mediaQuality = 72,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var staging = Path.Combine(TinyFile.TempRoot, "compress-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var regularArchive = Path.Combine(staging, "regular.tiny");
            TinyFile.Pack(source, regularArchive, options, thumbnail, storeIfLarger, progress, ct);

            if (!optimizeMedia) { File.Copy(regularArchive, destination, true); return false; }
            var optimized = await TryOptimizeAsync(source, staging, mediaQuality, ct);
            if (optimized is null) { File.Copy(regularArchive, destination, true); return false; }

            var optimizedArchive = Path.Combine(staging, "optimized.tiny");
            TinyFile.Pack(optimized, optimizedArchive, options, thumbnail, storeIfLarger, null, ct);
            if (new FileInfo(optimizedArchive).Length >= new FileInfo(regularArchive).Length)
            {
                File.Copy(regularArchive, destination, true);
                return false;
            }

            File.Copy(optimizedArchive, destination, true);
            return true;
        }
        finally
        {
            try { Directory.Delete(staging, true); } catch { }
        }
    }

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
