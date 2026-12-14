# Benchmark method

Run the harness with:

```powershell
dotnet run --project Tiny.Benchmarks -c Release
```

It generates three deterministic 1 MiB inputs: repeated text, repeated `A` bytes, and pseudo-random bytes seeded with a fixed value. Each input is packed five times with the production `TinyFile` writer using Store, Deflate, and Brotli at levels 4, 9, and 11. The harness verifies each archive can be decoded to the recorded byte count, then reports archive bytes, size change, median elapsed time, and input throughput.

The recorded run in [`results.csv`](results.csv) was captured on Windows 11 build 10.0.26300, .NET 8.0.28, 13th Gen Intel Core i5-13400F (16 logical CPUs), Release configuration. It is an example baseline, not a performance promise. CPU, runtime, power profile, storage, and background load change the timing.

The harness turns off the app's **Skip compression when it doesn't help** fallback so the raw codec outputs are visible. Normal app settings use that fallback by default. These synthetic samples are not a real-world image or video test suite, and the optional JPEG/video re-encoding path is not measured. For comparisons, run on the same machine and compare the output sizes and timings for identical inputs.

The current archive verification checks that decoding yields the recorded number of bytes; the format does not currently store a cryptographic checksum.
