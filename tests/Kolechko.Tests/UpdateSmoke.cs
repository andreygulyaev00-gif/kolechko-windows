using System.Net;
using System.Text.Json;
using Kolechko;

internal static class UpdateSmoke
{
    private const string Repo = "example/kolechko";
    private const string Asset = "Kolechko-Windows-x64-Setup.exe";
    private static readonly Version Installed = new(0, 2, 0, 0);

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (request.RequestUri?.AbsoluteUri != $"https://api.github.com/repos/{Repo}/releases/latest" ||
                request.Headers.UserAgent.Count == 0)
                throw new InvalidOperationException("Unexpected GitHub release request.");
            return Task.FromResult(send(request));
        }
    }

    public static void Check()
    {
        string Json(string tag, string name = Asset, bool prerelease = false, bool draft = false, string state = "uploaded",
            string? digest = null) =>
            JsonSerializer.Serialize(new
            {
                tag_name = tag, draft, prerelease,
                assets = new[] { new { name, state, size = 120, digest, browser_download_url = "https://example.invalid/misdirected" } }
            });
        KolechkoUpdate? Read(string json, HttpStatusCode status = HttpStatusCode.OK, CancellationToken cancel = default, bool installedBeta = false)
        {
            using var client = new HttpClient(new Stub(_ => new(status) { Content = new StringContent(json) }));
            return KolechkoUpdates.FindAsync(client, Repo, Installed, Asset, cancel, installedBeta).GetAwaiter().GetResult();
        }

        var update = Read(Json("v0.10.0"));
        if (update?.CanDownload != false || Read(Json("v0.10.0", digest: "bogus"))?.CanDownload != false ||
            Read(Json("v0.10.0", digest: "sha256:" + new string('f', 64)))?.CanDownload != true)
            throw new InvalidOperationException("Only a SHA-256 digest enables verified in-app downloads.");
        if (Read(Json("v0.2.0"), installedBeta: true) == null)
            throw new InvalidOperationException("A prerelease should offer its stable successor.");
        if (update?.Version.ToString() != "0.10.0" ||
            update.Installer.AbsoluteUri != $"https://github.com/{Repo}/releases/download/v0.10.0/{Asset}")
            throw new InvalidOperationException("A newer stable version must link directly to the expected GitHub installer.");
        foreach (var json in new[] { Json("0.2.0"), Json("v0.1.99"), Json("v1.0.0", prerelease: true),
            Json("v1.0.0", draft: true), Json("v1.0.0-beta"), Json("v1.0.0/other"), Json("v1.0.0", "wrong-architecture.exe"),
            Json("v1.0.0", state: "starter"), "invalid json", "{}" })
            if (Read(json) != null) throw new InvalidOperationException($"Unexpected update for {json}");
        if (Read(Json("v2.0.0"), HttpStatusCode.NotFound) != null ||
            Read(Json("v2.0.0"), cancel: new CancellationToken(true)) != null)
            throw new InvalidOperationException("Missing or cancelled checks must be silent.");
        Task.Run(() => InstallerDownloadSmoke.CheckAsync(Asset)).GetAwaiter().GetResult();
    }
}
