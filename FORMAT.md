# The .tiny file format

A `.tiny` file holds **one** file (not a folder), compressed, plus a few facts about it. All numbers are little-endian.
Strings are UTF-8 with a 7-bit-encoded length prefix (the .NET `BinaryWriter.Write(string)` encoding).

## Version 3 (current)

| Field | Size | Notes |
|---|---|---|
| Signature | 4 | `TINY` |
| Version | 1 | `3` |
| Flags | 2 | bit 0 **Lossy** (stored file is a re-encoded version of the original), bit 1 **NotByteIdentical** (same content, different bytes), bit 2 **HasHash**, bit 3 **HasTimestamp** |
| Method | 1 | `0` Store, `1` Deflate (zlib), `2` Brotli |
| Transform | 1 | `0` none, `1` JPEG → JPEG XL (lossless transcode), `2` PNG → JPEG XL (lossless), `3` WAV → FLAC, `4` x86/x64 program filter |
| Restored name | string | the file you get back |
| Original name | string | the file that was compressed (differs from the restored name for re-encoded video) |
| Original size | 8 | bytes of the file that was compressed |
| Restored size | 8 | bytes of the file you get back |
| Modified time | 8 | UTC ticks of the original's last-write time, `0` if unknown |
| SHA-256 | 32 | of the **restored** file |
| Preview length | 4 | `0` if none (at most 16 MB) |
| Preview | n | image of the original file's icon/thumbnail, readable without decompressing |
| Payload | rest | the **Method** codec's output for the (optionally transformed) file |

### Restoring

1. Decode the payload with **Method**.
2. If **Transform** is not `0`, run the inverse step (`djxl` for JPEG XL, `flac -d` for FLAC) on the result.
3. Check the size and SHA-256. If they do not match the file is damaged, and nothing is kept.
4. Set the last-write time.

### What each transform promises

| Transform | Restores | Typical saving |
|---|---|---|
| JPEG → JPEG XL | the **identical JPEG file** (byte for byte) | 15–20% |
| WAV → FLAC | the **identical WAV file** (byte for byte, header and chunks included) | 30–50% |
| PNG → JPEG XL | **identical pixels**; the PNG's bytes (and some extra chunks) can differ | 30–50% |
| x86/x64 program filter | the **identical file** (byte for byte) | 10–15% on top of normal compression |

Tiny restores every transformed file right after creating it and compares it with the original. If the result is not as
promised (some JPEGs with extra data after the image are refused by the encoder, for example), or the saving is under 3%,
that file is stored with the normal codec instead.

### The program filter (transform 4)

For Windows programs (PE files for x86 or x64) the payload is the file after the x86 "BCJ" branch converter, then the
codec. The converter is the one used by xz and 7-Zip (the output is identical to xz's `--x86` filter): CALL/JMP
(`E8`/`E9`) distances are turned into absolute addresses, which is exactly reversible. To restore, decode the payload,
then run the inverse conversion from the start of the stream (offset 0); the last four bytes of the file are copied
unchanged. Tiny tries it only for files from 32 KB to 192 MB, with Brotli quality 11 and a 16 MB window for files up to
32 MB, and keeps it only when the archive is smaller than the plain one.

### Lossy archives

When video optimization is used, the *re-encoded* video is what gets stored: **Lossy** is set, *Original size* is the size
of the real original, and the SHA-256 is of the re-encoded video. Restoring gives the re-encoded video, not the original.

## Older versions

* **Version 2**: `TINY`, `2`, method(1), name, size(8), preview length(4), preview, payload. No transform, checksum or timestamp.
* **Version 1**: `TINY`, `1`, name, size(8), preview length(4), preview, payload (always Brotli).

Both are still readable.

## Notes for other implementations

* The three methods and the JPEG XL / FLAC steps are standard formats; any tool that can decode them can read a payload.
* Writers should leave the checksum field zero only if they cannot compute it, and clear **HasHash** in that case.
* Readers should refuse a version newer than they know.
