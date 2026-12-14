using System.Buffers;
using System.IO.Compression;
using System.Text;

namespace Tiny;

public enum TinyMethod : byte { Store = 0, Deflate = 1, Brotli = 2 }

/// <summary>Level: Brotli quality 0-11 (Deflate maps it to fast/balanced/max). Window: Brotli window bits 10-24.</summary>
public sealed record TinyOptions(TinyMethod Method, int Level, int Window);

public sealed record TinyInfo(string OriginalName, long OriginalSize, TinyMethod Method,
                              byte[] Thumbnail, long PayloadOffset);

/// <summary>
/// .tiny layout v2 (little-endian):
///   "TINY" | version(1) | method(1) | original name (length-prefixed UTF-8) | original size (int64)
///   | thumbnail length (int32) | thumbnail bytes | payload (runs to end of file)
/// v1 files (no method byte) are always Brotli and are still readable.
/// </summary>
public static class TinyFile
{
    public const string Extension = ".tiny";
    static readonly byte[] Magic = "TINY"u8.ToArray();
    const byte Version = 2;

    // ---------- writing ----------

    public static void Pack(string source, string dest, TinyOptions options, byte[]? thumbnail,
        bool storeIfLarger, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var length = new FileInfo(source).Length;
        var payload = PackCore(source, dest, options, thumbnail, length, progress, ct);
        if (storeIfLarger && options.Method != TinyMethod.Store && payload >= length)
            PackCore(source, dest, options with { Method = TinyMethod.Store }, thumbnail, length, null, ct);
    }

    static long PackCore(string source, string dest, TinyOptions opt, byte[]? thumb, long length,
        IProgress<double>? progress, CancellationToken ct)
    {
        using var input = File.OpenRead(source);
        using var output = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 81920);

        using (var w = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
        {
            thumb ??= [];
            w.Write(Magic);
            w.Write(Version);
            w.Write((byte)opt.Method);
            w.Write(Path.GetFileName(source));
            w.Write(length);
            w.Write(thumb.Length);
            w.Write(thumb);
        }
        var headerEnd = output.Position;

        switch (opt.Method)
        {
            case TinyMethod.Store:
                Copy(input, output, length, progress, ct);
                break;
            case TinyMethod.Deflate:
                using (var z = new ZLibStream(output, DeflateLevel(opt.Level), leaveOpen: true))
                    Copy(input, z, length, progress, ct);
                break;
            default:
                BrotliCompress(input, output, opt.Level, opt.Window, length, progress, ct);
                break;
        }
        output.Flush();
        return output.Length - headerEnd;
    }

    static CompressionLevel DeflateLevel(int level) =>
        level <= 3 ? CompressionLevel.Fastest : level <= 8 ? CompressionLevel.Optimal : CompressionLevel.SmallestSize;

    static void Copy(Stream src, Stream dst, long length, IProgress<double>? progress, CancellationToken ct)
    {
        var buf = new byte[81920];
        long done = 0; int n;
        while ((n = src.Read(buf, 0, buf.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            dst.Write(buf, 0, n);
            done += n;
            progress?.Report(length == 0 ? 1 : (double)done / length);
        }
    }

    // BrotliStream can't set window size in .NET 8, so drive the encoder directly.
    static void BrotliCompress(Stream input, Stream output, int quality, int window, long length,
        IProgress<double>? progress, CancellationToken ct)
    {
        var enc = new BrotliEncoder(Math.Clamp(quality, 0, 11), Math.Clamp(window, 10, 24));
        try
        {
            var inBuf = new byte[81920];
            var outBuf = new byte[81920];
            long done = 0; int read;
            while ((read = input.Read(inBuf, 0, inBuf.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                int offset = 0;
                while (offset < read)
                {
                    var st = enc.Compress(inBuf.AsSpan(offset, read - offset), outBuf,
                        out int consumed, out int written, false);
                    if (st == OperationStatus.InvalidData) throw new InvalidDataException("Compression failed.");
                    offset += consumed;
                    if (written > 0) output.Write(outBuf, 0, written);
                }
                done += read;
                progress?.Report(length == 0 ? 1 : (double)done / length);
            }
            OperationStatus s;
            do
            {
                s = enc.Compress(ReadOnlySpan<byte>.Empty, outBuf, out _, out int w, true);
                if (w > 0) output.Write(outBuf, 0, w);
            } while (s == OperationStatus.DestinationTooSmall);
        }
        finally { enc.Dispose(); }
    }

    // ---------- reading ----------

    public static TinyInfo ReadInfo(string path)
    {
        using var fs = File.OpenRead(path);
        using var r = new BinaryReader(fs, Encoding.UTF8);
        if (!r.ReadBytes(4).AsSpan().SequenceEqual(Magic))
            throw new InvalidDataException("This is not a .tiny file.");
        var version = r.ReadByte();
        if (version > Version) throw new InvalidDataException("This file was made by a newer version of Tiny.");
        var method = version >= 2 ? (TinyMethod)r.ReadByte() : TinyMethod.Brotli;
        var name = r.ReadString();
        var size = r.ReadInt64();
        var thumb = r.ReadBytes(r.ReadInt32());
        return new TinyInfo(name, size, method, thumb, fs.Position);
    }

    static void Decode(string path, TinyInfo info, Stream destination, CancellationToken ct)
    {
        using var fs = File.OpenRead(path);
        fs.Position = info.PayloadOffset;
        Stream src = info.Method switch
        {
            TinyMethod.Store => fs,
            TinyMethod.Deflate => new ZLibStream(fs, CompressionMode.Decompress),
            _ => new BrotliStream(fs, CompressionMode.Decompress),
        };
        using (src) Copy(src, destination, info.OriginalSize, null, ct);
    }

    /// <summary>Restores the original file into a private temp folder and returns its path.</summary>
    public static string UnpackToTemp(string path, CancellationToken ct = default)
    {
        var info = ReadInfo(path);
        var dir = Path.Combine(TempRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, SafeName(info.OriginalName));
        using (var output = File.Create(target)) Decode(path, info, output, ct);
        return target;
    }

    /// <summary>Restores the original next to the .tiny file (never overwrites; adds " (1)" if needed).</summary>
    public static string ExtractBeside(string tinyPath, CancellationToken ct = default)
    {
        var info = ReadInfo(tinyPath);
        var folder = Path.GetDirectoryName(Path.GetFullPath(tinyPath))!;
        var safe = SafeName(info.OriginalName);
        var target = Path.Combine(folder, safe);
        for (var i = 1; File.Exists(target); i++)
            target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(safe)} ({i}){Path.GetExtension(safe)}");
        using (var output = File.Create(target)) Decode(tinyPath, info, output, ct);
        return target;
    }

    static string SafeName(string name) => string.Concat(Path.GetFileName(name)
        .Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    /// <summary>True when the .tiny decodes to exactly the original size. Used before deleting an original.</summary>
    public static bool Verify(string path)
    {
        try
        {
            var info = ReadInfo(path);
            var counter = new CountingStream();
            Decode(path, info, counter, default);
            return counter.Count == info.OriginalSize;
        }
        catch { return false; }
    }

    sealed class CountingStream : Stream
    {
        public long Count;
        public override void Write(byte[] b, int o, int c) => Count += c;
        public override void Write(ReadOnlySpan<byte> b) => Count += b.Length;
        public override void Flush() { }
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => Count;
        public override long Position { get => Count; set => throw new NotSupportedException(); }
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
    }

    public static string TempRoot => Path.Combine(Path.GetTempPath(), "Tiny");

    public static void CleanupOldTemp()
    {
        try
        {
            if (!Directory.Exists(TempRoot)) return;
            foreach (var d in Directory.GetDirectories(TempRoot))
                if (Directory.GetCreationTimeUtc(d) < DateTime.UtcNow.AddDays(-1))
                    try { Directory.Delete(d, true); } catch { }
        }
        catch { }
    }
}
