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
    public bool AutoUpdate { get; set; } = false;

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
                return JsonSerializer.Deserialize<TinySettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { }
        return new();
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
