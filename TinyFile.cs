using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Tiny;

public enum TinyMethod : byte { Store = 0, Deflate = 1, Brotli = 2 }

/// <summary>Level: Brotli quality 0-11 (Deflate maps it to fast/balanced/max). Window: Brotli window bits 10-24.</summary>
public sealed record TinyOptions(TinyMethod Method, int Level, int Window);

/// <summary>A content-aware step that runs before the general-purpose codec (see TinyTransforms).</summary>
public enum TinyTransform : byte
{
    None = 0,
    JpegToJxl = 1,   // JPEG -> JPEG XL lossless transcode; restores the identical JPEG file
    PngToJxl = 2,    // PNG -> JPEG XL lossless; restores identical pixels (file bytes may differ)
    WavToFlac = 3,   // WAV -> FLAC; restores the identical WAV file
    ExeFilter = 4,   // x86/x64 program (.exe/.dll): code-address filter before the codec; restores the identical file
}

[Flags]
public enum TinyFlags : ushort
{
    None = 0,
    /// <summary>The stored file is a re-encoded, smaller version of the original (video optimization).</summary>
    Lossy = 1,
    /// <summary>Restores identical content (for example pixels), but the bytes of the file may differ.</summary>
    NotByteIdentical = 2,
    /// <summary>The header carries the SHA-256 of the restored file.</summary>
    HasHash = 4,
    /// <summary>The header carries the original last-modified time.</summary>
    HasTimestamp = 8,
}

public sealed record TinyInfo(
    int Version,
    string OriginalName,       // the file that was compressed
    string RestoredName,       // the file you get back (differs from OriginalName for re-encoded video)
    long OriginalSize,         // size of the file that was compressed
    long RestoredSize,         // size of the file you get back
    TinyMethod Method,
    TinyTransform Transform,
    TinyFlags Flags,
    byte[] Sha256,
    DateTime? ModifiedUtc,
    byte[] Thumbnail,
    long PayloadOffset);

public sealed record TinyPackOptions
{
    public TinyOptions Compression { get; init; } = new(TinyMethod.Brotli, 9, 22);
    public byte[]? Thumbnail { get; init; }
    /// <summary>If the result is not smaller than the source, store it uncompressed.</summary>
    public bool StoreIfLarger { get; init; } = true;
    /// <summary>Spot-check big files and skip compression for data that is already compressed (video, zip, ...).</summary>
    public bool SkipIncompressible { get; init; } = true;
    public bool JpegLossless { get; init; } = true;
    public bool PngPixelLossless { get; init; } = false;
    public bool WavToFlac { get; init; } = true;
    /// <summary>Programs (.exe/.dll for x86/x64): try the code filter and keep it when it makes the archive smaller.</summary>
    public bool ExecutableFilter { get; init; } = true;
    /// <summary>JPEG XL effort 1-9 (higher is slower and a little smaller).</summary>
    public int ImageEffort { get; init; } = 7;

    // For callers that pack a file they produced from the real original (re-encoded video).
    public string? OriginalName { get; init; }
    public long? OriginalSize { get; init; }
    public DateTime? OriginalModifiedUtc { get; init; }
    public bool Lossy { get; init; }

    public IProgress<double>? Progress { get; init; }
}

public sealed record TinyPackResult(TinyTransform Transform, TinyMethod Method, long SourceSize, long ArchiveSize,
    TinyFlags Flags, string? Note);

/// <summary>
/// .tiny layout (little-endian). Version 3:
///   "TINY" | version(1)=3 | flags(2) | method(1) | transform(1)
///   | restored name | original name   (length-prefixed UTF-8)
///   | original size(8) | restored size(8) | modified time, UTC ticks (8, 0 = unknown)
///   | SHA-256 of the restored file (32) | thumbnail length(4) | thumbnail bytes
///   | payload (runs to end of file): the general-purpose codec's output for the (optionally transformed) file
/// Version 2 (no transform/hash) and version 1 (Brotli only) are still readable.
/// See FORMAT.md.
/// </summary>
public static class TinyFile
{
    public const string Extension = ".tiny";
    static readonly byte[] Magic = "TINY"u8.ToArray();
    const byte Version = 3;

    /// <summary>The format version this build writes (shown on the About page).</summary>
    public static int FormatVersion => Version;
    const int MaxThumbnail = 16 * 1024 * 1024;

    // ---------- writing ----------

    /// <summary>Plain compression only (no content-aware transforms). Kept for callers that just need the codecs.</summary>
    public static void Pack(string source, string dest, TinyOptions options, byte[]? thumbnail,
        bool storeIfLarger, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        Pack(source, dest, new TinyPackOptions
        {
            Compression = options, Thumbnail = thumbnail, StoreIfLarger = storeIfLarger, Progress = progress,
            SkipIncompressible = false, JpegLossless = false, PngPixelLossless = false, WavToFlac = false, ExecutableFilter = false,
        }, ct);
    }

    public static TinyPackResult Pack(string source, string dest, TinyPackOptions o, CancellationToken ct = default)
    {
        var src = new FileInfo(source);
        var sourceSize = src.Length;
        var originalName = o.OriginalName ?? src.Name;
        var originalSize = o.OriginalSize ?? sourceSize;
        var modified = o.OriginalModifiedUtc ?? src.LastWriteTimeUtc;
        var flags = TinyFlags.HasHash | TinyFlags.HasTimestamp | (o.Lossy ? TinyFlags.Lossy : TinyFlags.None);
        var temp = dest + ".part";

        TransformPlan? plan = null;
        string? note = null;
        try
        {
            plan = TinyTransforms.TryPlan(source, sourceSize, o, ct);
            var method = TinyMethod.Store;
            var transform = TinyTransform.None;

            if (plan is not null)
            {
                // Already-compressed payload (JXL/FLAC): store it as is.
                transform = plan.Transform;
                flags |= plan.Flags;
                using (var output = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920))
                {
                    WriteHeader(output, flags, method, transform, plan.RestoredName ?? src.Name, originalName,
                        originalSize, plan.RestoredSize, modified, plan.Sha256, o.Thumbnail, out _);
                    using var payload = File.OpenRead(plan.PayloadPath);
                    CopyPlain(payload, output, null, ct);
                }
                o.Progress?.Report(1);
                note = TinyTransforms.Describe(plan.Transform);
            }
            else
            {
                method = WritePlain(source, temp, o, src.Name, originalName, originalSize, sourceSize, modified, flags,
                    filtered: false, ct);

                // Programs: try the x86/x64 code filter as well and keep whichever archive is smaller.
                if (o.ExecutableFilter && method != TinyMethod.Store && TinyTransforms.IsFilterCandidate(source, sourceSize))
                {
                    var alternative = temp + ".bcj";
                    try
                    {
                        // Programs are usually small and compress well, so use Brotli's strongest setting for them
                        // (unless the user chose a fast mode or a large file would take too long).
                        var strongest = o.Compression.Method == TinyMethod.Brotli && o.Compression.Level >= 9 && sourceSize <= 32L * 1024 * 1024
                            ? new TinyOptions(TinyMethod.Brotli, 11, 24)
                            : o.Compression;
                        var altMethod = WritePlain(source, alternative, o with { Progress = null, Compression = strongest },
                            src.Name, originalName, originalSize, sourceSize, modified, flags, filtered: true, ct);
                        if (new FileInfo(alternative).Length < new FileInfo(temp).Length)
                        {
                            File.Move(alternative, temp, true);
                            method = altMethod;
                            transform = TinyTransform.ExeFilter;
                            note = TinyTransforms.Describe(transform);
                        }
                    }
                    finally { try { if (File.Exists(alternative)) File.Delete(alternative); } catch { } }
                }
                else if (method == TinyMethod.Store && o.SkipIncompressible) note = "stored (already compressed data)";
            }

            File.Move(temp, dest, overwrite: true);
            return new TinyPackResult(transform, method, sourceSize, new FileInfo(dest).Length, flags, note);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            plan?.Dispose();
        }
    }

    /// <summary>Writes a complete archive for <paramref name="source"/> (optionally through the x86 code filter).</summary>
    static TinyMethod WritePlain(string source, string path, TinyPackOptions o, string restoredName, string originalName,
        long originalSize, long sourceSize, DateTime modified, TinyFlags flags, bool filtered, CancellationToken ct)
    {
        using var output = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920);
        using var file = File.OpenRead(source);
        var method = ChooseMethod(file, sourceSize, o);
        var codec = o.Compression with { Method = method };
        var transform = filtered ? TinyTransform.ExeFilter : TinyTransform.None;

        WriteHeader(output, flags, method, transform, restoredName, originalName, originalSize, sourceSize, modified,
            new byte[32], o.Thumbnail, out var hashPosition);
        var headerEnd = output.Position;

        // The checksum is always of the original file, even when the codec sees filtered bytes.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] digest;
        if (filtered)
        {
            using (var again = File.OpenRead(source)) CopyPlain(again, Stream.Null, hash, ct);
            digest = hash.GetHashAndReset();
            using var feed = new X86EncodeReadStream(file);
            using var ignored = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            CompressStream(feed, output, codec, sourceSize, ignored, o.Progress, ct);
        }
        else
        {
            CompressStream(file, output, codec, sourceSize, hash, o.Progress, ct);
            digest = hash.GetHashAndReset();
        }
        output.Flush();

        var payloadSize = output.Length - headerEnd;
        output.Position = hashPosition;
        output.Write(digest);

        if (!filtered && o.StoreIfLarger && method != TinyMethod.Store && payloadSize >= sourceSize)
        {
            // Compression made it bigger: redo as Store (the checksum already written stays valid).
            output.SetLength(headerEnd);
            output.Position = headerEnd;
            file.Position = 0;
            CopyPlain(file, output, null, ct);
            method = TinyMethod.Store;
            output.Position = 7;                 // method byte: magic 4 + version 1 + flags 2
            output.WriteByte((byte)method);
        }
        output.Flush();
        return method;
    }

    static TinyMethod ChooseMethod(FileStream input, long length, TinyPackOptions o)
    {
        var wanted = o.Compression.Method;
        if (wanted == TinyMethod.Store) return wanted;
        if (o.SkipIncompressible && LooksIncompressible(input, length)) return TinyMethod.Store;
        return wanted;
    }

    /// <summary>Compress a few samples quickly; if they barely shrink, the file is already compressed.</summary>
    static bool LooksIncompressible(Stream input, long length)
    {
        const int sample = 128 * 1024;
        if (length < 4L * 1024 * 1024) return false;
        var buffer = new byte[sample];
        var target = new byte[BrotliEncoder.GetMaxCompressedLength(sample)];
        long total = 0, packed = 0;
        foreach (var position in new[] { 0L, length / 3, 2 * length / 3, Math.Max(0, length - sample) })
        {
            input.Position = position;
            var n = ReadFully(input, buffer, sample);
            if (n <= 0) continue;
            if (!BrotliEncoder.TryCompress(buffer.AsSpan(0, n), target, out var written, 3, 18)) written = n;
            total += n; packed += written;
        }
        input.Position = 0;
        return total > 0 && packed > total * 0.97;
    }

    static int ReadFully(Stream s, byte[] buffer, int count)
    {
        var read = 0;
        while (read < count)
        {
            var n = s.Read(buffer, read, count - read);
            if (n <= 0) break;
            read += n;
        }
        return read;
    }

    static long WriteHeader(Stream output, TinyFlags flags, TinyMethod method, TinyTransform transform,
        string restoredName, string originalName, long originalSize, long restoredSize, DateTime modifiedUtc,
        byte[] sha256, byte[]? thumbnail, out long hashPosition)
    {
        thumbnail ??= [];
        if (thumbnail.Length > MaxThumbnail) thumbnail = [];
        using var w = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        w.Write((ushort)flags);
        w.Write((byte)method);
        w.Write((byte)transform);
        w.Write(restoredName);
        w.Write(originalName);
        w.Write(originalSize);
        w.Write(restoredSize);
        w.Write(modifiedUtc.Ticks);
        w.Flush();
        hashPosition = output.Position;
        w.Write(sha256, 0, 32);
        w.Write(thumbnail.Length);
        w.Write(thumbnail);
        w.Flush();
        return output.Position;
    }

    static CompressionLevel DeflateLevel(int level) =>
        level <= 3 ? CompressionLevel.Fastest : level <= 8 ? CompressionLevel.Optimal : CompressionLevel.SmallestSize;

    static void CompressStream(Stream input, Stream output, TinyOptions opt, long length,
        IncrementalHash hash, IProgress<double>? progress, CancellationToken ct)
    {
        switch (opt.Method)
        {
            case TinyMethod.Store:
                CopyPlain(input, output, hash, ct, length, progress);
                break;
            case TinyMethod.Deflate:
                using (var z = new ZLibStream(output, DeflateLevel(opt.Level), leaveOpen: true))
                    CopyPlain(input, z, hash, ct, length, progress);
                break;
            default:
                BrotliCompress(input, output, opt.Level, opt.Window, length, hash, progress, ct);
                break;
        }
    }

    static void CopyPlain(Stream src, Stream dst, IncrementalHash? hash, CancellationToken ct,
        long length = 0, IProgress<double>? progress = null)
    {
        var buf = new byte[81920];
        long done = 0; int n;
        while ((n = src.Read(buf, 0, buf.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            hash?.AppendData(buf, 0, n);
            dst.Write(buf, 0, n);
            done += n;
            if (length > 0) progress?.Report((double)done / length);
        }
    }

    // BrotliStream can't set the window size in .NET 8, so drive the encoder directly.
    static void BrotliCompress(Stream input, Stream output, int quality, int window, long length,
        IncrementalHash hash, IProgress<double>? progress, CancellationToken ct)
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
                hash.AppendData(inBuf, 0, read);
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
        if (fs.Length < 6 || !r.ReadBytes(4).AsSpan().SequenceEqual(Magic))
            throw new InvalidDataException("This is not a .tiny file.");
        var version = r.ReadByte();
        if (version is 0 or > Version) throw new InvalidDataException("This file was made by a newer version of Tiny.");

        if (version < 3)
        {
            var method = version >= 2 ? (TinyMethod)r.ReadByte() : TinyMethod.Brotli;
            var name = r.ReadString();
            var size = r.ReadInt64();
            var thumb = ReadThumbnail(r, fs);
            return new TinyInfo(version, name, name, size, size, method, TinyTransform.None, TinyFlags.None,
                new byte[32], null, thumb, fs.Position);
        }

        var flags = (TinyFlags)r.ReadUInt16();
        var m = (TinyMethod)r.ReadByte();
        var t = (TinyTransform)r.ReadByte();
        var restoredName = r.ReadString();
        var originalName = r.ReadString();
        var originalSize = r.ReadInt64();
        var restoredSize = r.ReadInt64();
        var ticks = r.ReadInt64();
        var sha = r.ReadBytes(32);
        var thumbnail = ReadThumbnail(r, fs);
        DateTime? modified = flags.HasFlag(TinyFlags.HasTimestamp) && ticks > 0 &&
                             ticks < DateTime.MaxValue.Ticks ? new DateTime(ticks, DateTimeKind.Utc) : null;
        return new TinyInfo(version, originalName, restoredName, originalSize, restoredSize, m, t, flags, sha,
            modified, thumbnail, fs.Position);
    }

    static byte[] ReadThumbnail(BinaryReader r, Stream fs)
    {
        var length = r.ReadInt32();
        if (length < 0 || length > MaxThumbnail || length > fs.Length - fs.Position)
            throw new InvalidDataException("The .tiny header is damaged.");
        return r.ReadBytes(length);
    }

    /// <summary>Reads the codec stream of a .tiny file into <paramref name="destination"/> (still transformed, if a transform was used).</summary>
    static void DecodePayload(string path, TinyInfo info, Stream destination, IncrementalHash? hash, CancellationToken ct)
    {
        using var fs = File.OpenRead(path);
        fs.Position = info.PayloadOffset;
        Stream src = info.Method switch
        {
            TinyMethod.Store => fs,
            TinyMethod.Deflate => new ZLibStream(fs, CompressionMode.Decompress),
            _ => new BrotliStream(fs, CompressionMode.Decompress),
        };
        using (src) CopyPlain(src, destination, hash, ct);
    }

    /// <summary>Restores the file to <paramref name="target"/> and checks it against the stored size and SHA-256.</summary>
    static void Restore(string path, TinyInfo info, string target, CancellationToken ct)
    {
        try
        {
            if (info.Transform == TinyTransform.None)
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using (var output = File.Create(target)) DecodePayload(path, info, output, hash, ct);
                CheckResult(info, new FileInfo(target).Length, hash.GetHashAndReset());
            }
            else if (info.Transform == TinyTransform.ExeFilter)
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using (var output = File.Create(target))
                using (var filter = new X86DecodeWriteStream(output, hash))
                {
                    DecodePayload(path, info, filter, null, ct);
                    filter.Complete();
                }
                CheckResult(info, new FileInfo(target).Length, hash.GetHashAndReset());
            }
            else
            {
                var work = Path.Combine(TempRoot, "restore-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(work);
                try
                {
                    var payload = Path.Combine(work, "payload.bin");
                    using (var output = File.Create(payload)) DecodePayload(path, info, output, null, ct);
                    TinyTransforms.Restore(info.Transform, payload, target, work, ct);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    using (var restored = File.OpenRead(target)) CopyPlain(restored, Stream.Null, hash, ct);
                    CheckResult(info, new FileInfo(target).Length, hash.GetHashAndReset());
                }
                finally { try { Directory.Delete(work, true); } catch { } }
            }

            if (info.ModifiedUtc is { } stamp) { try { File.SetLastWriteTimeUtc(target, stamp); } catch { } }
        }
        catch
        {
            try { if (File.Exists(target)) File.Delete(target); } catch { }
            throw;
        }
    }

    static void CheckResult(TinyInfo info, long length, byte[] digest)
    {
        if (info.RestoredSize != length) throw new InvalidDataException("The file is damaged (size does not match).");
        if (info.Flags.HasFlag(TinyFlags.HasHash) && !digest.AsSpan().SequenceEqual(info.Sha256))
            throw new InvalidDataException("The file is damaged (checksum does not match).");
    }

    /// <summary>Restores the original file into a private temp folder and returns its path.</summary>
    public static string UnpackToTemp(string path, CancellationToken ct = default)
    {
        var info = ReadInfo(path);
        var dir = Path.Combine(TempRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, SafeName(info.RestoredName));
        Restore(path, info, target, ct);
        return target;
    }

    /// <summary>Restores the original next to the .tiny file (never overwrites; adds " (1)" if needed).</summary>
    public static string ExtractBeside(string tinyPath, CancellationToken ct = default)
    {
        var info = ReadInfo(tinyPath);
        var folder = Path.GetDirectoryName(Path.GetFullPath(tinyPath))!;
        var safe = SafeName(info.RestoredName);
        var target = Path.Combine(folder, safe);
        for (var i = 1; File.Exists(target); i++)
            target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(safe)} ({i}){Path.GetExtension(safe)}");
        Restore(tinyPath, info, target, ct);
        return target;
    }

    static string SafeName(string name) => string.Concat(Path.GetFileName(name)
        .Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    /// <summary>True when the archive restores to exactly the stored size and checksum.</summary>
    public static bool Verify(string path)
    {
        try
        {
            var info = ReadInfo(path);
            if (info.Transform == TinyTransform.None)
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using var counter = new CountingStream();
                DecodePayload(path, info, counter, hash, default);
                CheckResult(info, counter.Count, hash.GetHashAndReset());
                return true;
            }
            if (info.Transform == TinyTransform.ExeFilter)
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using var counter = new CountingStream();
                using (var filter = new X86DecodeWriteStream(counter, hash))
                {
                    DecodePayload(path, info, filter, null, default);
                    filter.Complete();
                }
                CheckResult(info, counter.Count, hash.GetHashAndReset());
                return true;
            }

            var probe = Path.Combine(TempRoot, "verify-" + Guid.NewGuid().ToString("N") + Path.GetExtension(info.RestoredName));
            Directory.CreateDirectory(TempRoot);
            try { Restore(path, info, probe, default); return true; }
            finally { try { File.Delete(probe); } catch { } }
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
