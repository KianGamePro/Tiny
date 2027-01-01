using System.Buffers.Binary;

namespace Tiny;

/// <summary>
/// The classic x86 "BCJ" branch converter used by xz and 7-Zip: in x86/x64 machine code, CALL (E8) and JMP (E9)
/// store a distance relative to where they are, so the same target looks different at every call site. Converting
/// those distances to absolute addresses makes repeats identical and lets the compressor find them.
/// The conversion is exactly reversible. It processes a stream in any chunk sizes (the last 4 bytes of each chunk
/// wait for more data) and gives the same result as processing the whole file at once.
/// </summary>
internal sealed class X86Filter
{
    readonly bool _encode;
    uint _pos;          // offset in the stream of the first byte passed to the next Process call
    uint _prevMask;

    public X86Filter(bool encode) => _encode = encode;

    static readonly bool[] Allowed = { true, true, true, false, true, false, false, false };
    static readonly int[] BitNumber = { 0, 1, 2, 2, 3, 3, 3, 3 };
    static bool IsSignByte(byte b) => b == 0x00 || b == 0xFF;

    /// <summary>Converts buf[offset .. offset+size) in place.</summary>
    /// <returns>How many bytes from the start are final. The rest (at most 4) must be passed again with more data.</returns>
    public int Process(byte[] buf, int offset, int size)
    {
        if (size <= 4) return 0;

        long previous = -1;
        var mask = _prevMask;
        var limit = size - 4;
        int i;
        for (i = 0; i < limit; i++)
        {
            if ((buf[offset + i] & 0xFE) != 0xE8) continue;

            var gap = i - previous;
            if (gap > 3)
            {
                mask = 0;
            }
            else
            {
                mask = (mask << (int)(gap - 1)) & 7;
                if (mask != 0)
                {
                    var b = buf[offset + i + 4 - BitNumber[mask]];
                    if (!Allowed[mask] || IsSignByte(b))
                    {
                        previous = i;
                        mask = (mask << 1) | 1;
                        continue;
                    }
                }
            }
            previous = i;

            if (IsSignByte(buf[offset + i + 4]))
            {
                var src = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(offset + i + 1, 4));
                uint dest;
                while (true)
                {
                    var here = _pos + (uint)i + 5;
                    dest = _encode ? src + here : src - here;
                    if (mask == 0) break;
                    var j = BitNumber[mask] * 8;
                    var b = (byte)(dest >> (24 - j));
                    if (!IsSignByte(b)) break;
                    src = dest ^ ((1u << (32 - j)) - 1);
                }
                dest &= 0x01FFFFFF;
                dest |= 0u - (dest & 0x01000000);
                BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(offset + i + 1, 4), dest);
                i += 4;
            }
            else
            {
                mask = (mask << 1) | 1;
            }
        }

        var end = i - previous;
        _prevMask = end > 3 ? 0 : mask << (int)(end - 1);
        _pos += (uint)i;
        return i;
    }
}

/// <summary>Reads a file and hands out its bytes with the x86 filter applied (used when compressing).</summary>
internal sealed class X86EncodeReadStream : Stream
{
    readonly Stream _inner;
    readonly X86Filter _filter = new(encode: true);
    readonly byte[] _buf = new byte[1 << 18];
    int _start, _ready, _filled;
    bool _eof;

    public X86EncodeReadStream(Stream inner) => _inner = inner;

    public override int Read(byte[] destination, int offset, int count)
    {
        while (_start == _ready)
        {
            if (_eof) return 0;
            var tail = _filled - _ready;                      // bytes that still wait for more data
            Buffer.BlockCopy(_buf, _ready, _buf, 0, tail);
            _start = 0; _ready = 0; _filled = tail;
            var n = _inner.Read(_buf, _filled, _buf.Length - _filled);
            if (n <= 0) { _eof = true; _ready = _filled; }    // the last few bytes pass through unchanged
            else { _filled += n; _ready = _filter.Process(_buf, 0, _filled); }
        }
        var take = Math.Min(count, _ready - _start);
        Buffer.BlockCopy(_buf, _start, destination, offset, take);
        _start += take;
        return take;
    }

    public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
    public override void SetLength(long v) => throw new NotSupportedException();
    public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
}

/// <summary>Receives filtered bytes and writes the original file out (used when restoring).</summary>
internal sealed class X86DecodeWriteStream : Stream
{
    readonly Stream _inner;
    readonly System.Security.Cryptography.IncrementalHash? _hash;
    readonly X86Filter _filter = new(encode: false);
    byte[] _buf = new byte[1 << 18];
    int _len;
    bool _done;

    public X86DecodeWriteStream(Stream inner, System.Security.Cryptography.IncrementalHash? hash)
    { _inner = inner; _hash = hash; }

    public override void Write(byte[] data, int offset, int count)
    {
        while (count > 0)
        {
            var n = Math.Min(count, _buf.Length - _len);
            Buffer.BlockCopy(data, offset, _buf, _len, n);
            _len += n; offset += n; count -= n;
            var ready = _filter.Process(_buf, 0, _len);
            Emit(ready);
        }
    }

    void Emit(int ready)
    {
        if (ready > 0)
        {
            _hash?.AppendData(_buf, 0, ready);
            _inner.Write(_buf, 0, ready);
        }
        Buffer.BlockCopy(_buf, ready, _buf, 0, _len - ready);
        _len -= ready;
    }

    /// <summary>Call once all data was written: the last few bytes are written unchanged.</summary>
    public void Complete()
    {
        if (_done) return;
        _done = true;
        Emit(_len);
    }

    public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => _inner.Flush();
    public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
    public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
    public override void SetLength(long v) => throw new NotSupportedException();
}
