using System.Text.Json;

namespace Tiny;

public enum Preset { Fast = 0, Balanced = 1, Smallest = 2, Custom = 3 }

public sealed class TinySettings
{
    public Preset Preset { get; set; } = Preset.Balanced;
    public TinyMethod Method { get; set; } = TinyMethod.Brotli; // used by Custom
    public int Level { get; set; } = 9;                         // used by Custom
    public int Window { get; set; } = 22;                       // used by Custom
    public bool IncludePreview { get; set; } = true;
    public bool StoreIfLarger { get; set; } = true;
    public bool DeleteOriginal { get; set; } = false;
    public bool OptimizeMedia { get; set; } = false;
    public int MediaQuality { get; set; } = 72;
    /// <summary>Check for updates when Tiny opens and show what's new. Nothing is installed until the user chooses to.</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>An update the user chose to skip (automatic checks stay quiet about it).</summary>
    public string SkippedUpdateVersion { get; set; } = "";
    public DateTime LastUpdateCheckUtc { get; set; } = DateTime.MinValue;
    /// <summary>Settings layout version. Older files get AutoUpdate switched on once (it became the default in 1.1.0).</summary>
    public int SettingsVersion { get; set; } = 0;
    const int CurrentSettingsVersion = 3;

    // --- Smart compression (format v3) ---
    /// <summary>JPEG photos -> JPEG XL lossless transcode. Restores the identical file.</summary>
    public bool SmartPhotos { get; set; } = true;
    /// <summary>WAV audio -> FLAC. Restores the identical file.</summary>
    public bool SmartAudio { get; set; } = true;
    /// <summary>Windows programs (.exe/.dll, x86/x64): code filter + strongest Brotli. Restores the identical file.</summary>
    public bool SmartExecutables { get; set; } = true;
    /// <summary>PNG images -> JPEG XL lossless. Restores identical pixels (the file's bytes can differ).</summary>
    public bool SmartPng { get; set; } = false;
    /// <summary>Spot-check big files and store already-compressed data instead of wasting time on it.</summary>
    public bool SkipIncompressible { get; set; } = true;
    /// <summary>Lossy: re-encode videos with ffmpeg at constant quality.</summary>
    public bool SmartVideo { get; set; } = true;
    public VideoCodec VideoCodec { get; set; } = VideoCodec.Hevc;
    public VideoQuality VideoQuality { get; set; } = VideoQuality.High;
    /// <summary>Encoder effort for video re-encoding. Re-encoding is slow, so the default is Fast.</summary>
    public VideoSpeed VideoSpeed { get; set; } = VideoSpeed.Fast;
    /// <summary>Use the graphics card's video encoder (NVIDIA, Intel or AMD) when ffmpeg and the card support it. On by default.</summary>
    public bool UseGpu { get; set; } = true;
    /// <summary>The user chose not to see the "ffmpeg is missing" popup on the main screen again.</summary>
    public bool HideFfmpegPrompt { get; set; } = false;
    /// <summary>Folder of the ffmpeg.exe (with ffprobe.exe) the user picked; empty = use Tools or PATH.</summary>
    public string FfmpegFolder { get; set; } = "";

    public TinyPackOptions ToPackOptions(byte[]? thumbnail, IProgress<double>? progress = null) => new()
    {
        Compression = ToOptions(),
        Thumbnail = thumbnail,
        StoreIfLarger = StoreIfLarger,
        SkipIncompressible = SkipIncompressible,
        JpegLossless = SmartPhotos,
        PngPixelLossless = SmartPng,
        WavToFlac = SmartAudio,
        ExecutableFilter = SmartExecutables,
        ImageEffort = Preset switch { Preset.Fast => 5, Preset.Smallest => 9, _ => 7 },
        Progress = progress,
    };

    public TinyOptions ToOptions() => Preset switch
    {
        Preset.Fast => new(TinyMethod.Brotli, 4, 20),
        Preset.Balanced => new(TinyMethod.Brotli, 9, 22),
        Preset.Smallest => new(TinyMethod.Brotli, 11, 24),
        _ => new(Method, Math.Clamp(Level, 0, 11), Math.Clamp(Window, 10, 24)),
    };

    public static string Describe(TinyOptions o) => o.Method switch
    {
        TinyMethod.Store => "Store only: no compression, instant",
        TinyMethod.Deflate => $"Deflate, {(o.Level <= 3 ? "fast" : o.Level <= 8 ? "balanced" : "maximum")}",
        _ => $"Brotli, level {o.Level}, {FormatWindow(o.Window)} window",
    };

    public static string FormatWindow(int bits)
    {
        long b = 1L << bits;
        return b >= 1 << 20 ? $"{b >> 20} MB" : $"{b >> 10} KB";
    }

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tiny", "settings.json");

    public static TinySettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<TinySettings>(File.ReadAllText(FilePath)) ?? new();
                if (loaded.SettingsVersion < CurrentSettingsVersion)
                {
                    // New defaults are applied once to existing settings.
                    if (loaded.SettingsVersion < 2) loaded.AutoUpdate = true;
                    if (loaded.SettingsVersion < 3) loaded.SmartVideo = loaded.UseGpu = true;
                    loaded.SettingsVersion = CurrentSettingsVersion;
                    loaded.Save();
                }
                TinyTools.FfmpegDirectory = string.IsNullOrWhiteSpace(loaded.FfmpegFolder) ? null : loaded.FfmpegFolder;
                return loaded;
            }
        }
        catch { }
        return new TinySettings { SettingsVersion = CurrentSettingsVersion };
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
