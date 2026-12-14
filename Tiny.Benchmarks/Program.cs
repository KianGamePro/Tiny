using System.Diagnostics;
using System.Text;
using Tiny;

const int sampleBytes = 1024 * 1024;
const int iterations = 5;
var root = Path.Combine(Path.GetTempPath(), "TinyBenchmarks", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
Console.WriteLine($"Tiny archive benchmark | .NET {Environment.Version} | {Environment.OSVersion} | {Environment.ProcessorCount} logical CPUs");
Console.WriteLine($"Input: {sampleBytes:N0} bytes per sample; {iterations} iterations; elapsed time is median.");
Console.WriteLine("sample,method,archive_bytes,smaller_percent,median_ms,throughput_mib_per_second");

var text = MakeText(sampleBytes);
var repeated = Enumerable.Repeat((byte)'A', sampleBytes).ToArray();
var random = new byte[sampleBytes];
new Random(20261214).NextBytes(random);
var samples = new[] { ("Text", text), ("Repeated", repeated), ("Random", random) };
var methods = new[]
{
    ("Store", new TinyOptions(TinyMethod.Store, 0, 20)),
    ("Deflate-Optimal", new TinyOptions(TinyMethod.Deflate, 6, 20)),
    ("Brotli-4", new TinyOptions(TinyMethod.Brotli, 4, 20)),
    ("Brotli-9", new TinyOptions(TinyMethod.Brotli, 9, 22)),
    ("Brotli-11", new TinyOptions(TinyMethod.Brotli, 11, 24)),
};

try
{
    foreach (var (sampleName, data) in samples)
    {
        var source = Path.Combine(root, sampleName + ".bin");
        await File.WriteAllBytesAsync(source, data);
        foreach (var (methodName, options) in methods)
        {
            var destination = Path.Combine(root, sampleName + "-" + methodName + ".tiny");
            var timings = new double[iterations];
            for (var i = 0; i < iterations; i++)
            {
                var timer = Stopwatch.StartNew();
                TinyFile.Pack(source, destination, options, null, storeIfLarger: false);
                timer.Stop();
                timings[i] = timer.Elapsed.TotalMilliseconds;
                if (!TinyFile.Verify(destination)) throw new InvalidDataException("Archive verification failed.");
            }
            Array.Sort(timings);
            var archiveBytes = new FileInfo(destination).Length;
            var smaller = 100.0 * (data.Length - archiveBytes) / data.Length;
            var medianMs = timings[timings.Length / 2];
            var throughput = data.Length / 1048576.0 / (medianMs / 1000.0);
            Console.WriteLine($"{sampleName},{methodName},{archiveBytes},{smaller:0.00},{medianMs:0.00},{throughput:0.00}");
        }
    }
}
finally
{
    try { Directory.Delete(root, recursive: true); } catch { }
}

static byte[] MakeText(int bytes)
{
    const string line = "Tiny packs one file into a portable archive. Repeated patterns compress well; already compressed data usually does not.\r\n";
    var pattern = Encoding.UTF8.GetBytes(line);
    var result = new byte[bytes];
    for (var offset = 0; offset < result.Length; offset += pattern.Length)
        Buffer.BlockCopy(pattern, 0, result, offset, Math.Min(pattern.Length, result.Length - offset));
    return result;
}
