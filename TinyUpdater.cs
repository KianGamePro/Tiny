using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Tiny;

internal sealed record TinyRelease(Version Version, Uri InstallerUri, string? Sha256, string Notes);

internal static class TinyUpdater
{
    const string LatestReleaseApi = "https://api.github.com/repos/KianGamePro/Tiny/releases/latest";
    static readonly HttpClient Client = CreateClient();

    static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("TinyUpdater", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static async Task<TinyRelease?> GetNewerReleaseAsync(CancellationToken cancellationToken = default)
    {
        using var response = await Client.GetAsync(LatestReleaseApi, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidOperationException("No public GitHub release is available yet.");
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = json.RootElement;
        var tag = root.GetProperty("tag_name").GetString()?.TrimStart('v', 'V');
        if (!Version.TryParse(tag, out var version))
            throw new InvalidDataException("The latest GitHub release has an invalid version tag.");
        var current = typeof(TinyUpdater).Assembly.GetName().Version ?? new Version(0, 0);
        if (version <= current) return null;

        var asset = root.GetProperty("assets").EnumerateArray()
            .FirstOrDefault(a => string.Equals(a.GetProperty("name").GetString(), "TinySetup.exe", StringComparison.OrdinalIgnoreCase));
        if (asset.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException("The latest GitHub release does not include TinySetup.exe.");
        var url = asset.GetProperty("browser_download_url").GetString();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var installerUri)
            || installerUri.Scheme != Uri.UriSchemeHttps
            || installerUri.Host != "github.com")
            throw new InvalidDataException("The release installer does not use a trusted GitHub HTTPS address.");

        string? digest = null;
        if (asset.TryGetProperty("digest", out var digestValue))
        {
            var value = digestValue.GetString();
            if (value?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true)
                digest = value[7..];
        }
        var notes = root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";
        return new TinyRelease(version, installerUri, digest, notes);
    }

    public static async Task DownloadAndInstallAsync(TinyRelease release, CancellationToken cancellationToken = default)
    {
        var folder = Path.Combine(Path.GetTempPath(), "Tiny", "Updates");
        Directory.CreateDirectory(folder);
        var partialPath = Path.Combine(folder, "TinySetup.exe.download");
        var installerPath = Path.Combine(folder, "TinySetup.exe");
        using (var response = await Client.GetAsync(release.InstallerUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var destination = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
            await source.CopyToAsync(destination, cancellationToken);
        }

        if (release.Sha256 is null)
        {
            File.Delete(partialPath);
            throw new InvalidDataException("GitHub did not provide a SHA-256 digest for this installer, so Tiny did not run it.");
        }
        await using (var file = File.OpenRead(partialPath))
        {
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
            if (!CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(actual), Convert.FromHexString(release.Sha256)))
            {
                File.Delete(partialPath);
                throw new InvalidDataException("The downloaded installer failed its SHA-256 check.");
            }
        }

        File.Move(partialPath, installerPath, true);
        var start = new ProcessStartInfo(installerPath)
        {
            UseShellExecute = true,
            Arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS"
        };
        _ = Process.Start(start) ?? throw new InvalidOperationException("Windows could not start the Tiny installer.");
    }
}
