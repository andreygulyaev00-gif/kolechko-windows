using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Kolechko;

internal sealed record KolechkoUpdate(Version Version, Uri Installer, string? Sha256 = null, long Size = 0)
{
    public bool CanDownload => Size is > 0 and <= 512L * 1024 * 1024 &&
        Sha256 is { Length: 64 } && Sha256.All(Uri.IsHexDigit);
}

internal static class KolechkoUpdates
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(8),
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    private sealed record Release(
        [property: JsonPropertyName("tag_name")] string? Tag,
        [property: JsonPropertyName("draft")] bool? Draft,
        [property: JsonPropertyName("prerelease")] bool? Prerelease,
        [property: JsonPropertyName("assets")] Asset?[]? Assets);
    private sealed record Asset(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("state")] string? State,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("digest")] string? Digest);

    internal static Task<KolechkoUpdate?> CheckAsync(CancellationToken cancellation)
    {
        var assembly = typeof(KolechkoUpdates).Assembly;
        string? repo = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "KolechkoReleaseRepository")?.Value;
        Version? installed = assembly.GetName().Version;
        string? asset = InstallerName();
        if (installed == null || asset == null || string.IsNullOrEmpty(repo) ||
            !Regex.IsMatch(repo, @"\A[A-Za-z0-9-]+/[A-Za-z0-9_][A-Za-z0-9._-]*\z"))
            return Task.FromResult<KolechkoUpdate?>(null);
        string? info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        bool prerelease = info?.Split('+')[0].Contains('-') == true;
        return FindAsync(Client, repo, installed, asset, cancellation, prerelease);
    }

    private static string? InstallerName() =>
        OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64
            ? "Kolechko-Windows-x64-Setup.exe" : null;

    internal static async Task<KolechkoUpdate?> FindAsync(HttpClient client, string repo, Version installed,
        string installerName, CancellationToken cancellation, bool installedIsPrerelease = false)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://api.github.com/repos/{repo}/releases/latest");
            request.Headers.UserAgent.ParseAdd("Kolechko/" + installed.ToString());
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await client.SendAsync(request, cancellation).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var release = await response.Content.ReadFromJsonAsync<Release>(cancellation).ConfigureAwait(false);
            if (release?.Draft != false || release.Prerelease != false || release.Tag == null ||
                !Regex.IsMatch(release.Tag, @"\Av?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z") ||
                !Version.TryParse(release.Tag.TrimStart('v'), out var version))
                return null;
            var installedStable = new Version(installed.Major, installed.Minor, Math.Max(installed.Build, 0));
            if (version < installedStable || (version == installedStable && !installedIsPrerelease)) return null;
            var asset = release.Assets?.FirstOrDefault(a => a?.Name == installerName && a.State == "uploaded" && a.Size > 0);
            if (asset == null) return null;

            // Build the URL from our repository and known installer name, not URLs in release metadata.
            var uri = new Uri($"https://github.com/{repo}/releases/download/{release.Tag}/{installerName}");
            string? digest = asset.Digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true
                ? asset.Digest[7..] : null;
            return new(version, uri, digest, asset.Size);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException or OperationCanceledException)
        {
            // An offline startup, expired request or incomplete release must not interrupt ring control.
            return null;
        }
    }
}
