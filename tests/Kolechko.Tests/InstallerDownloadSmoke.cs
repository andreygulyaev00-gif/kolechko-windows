using System.Net;
using System.Security.Cryptography;
using Kolechko;

internal static class InstallerDownloadSmoke
{
    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) =>
            Task.FromResult(send(request));
    }

    // Synchronous callback makes the cancellation boundary deterministic.
    private sealed class Counter(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    internal static async Task CheckAsync(string asset)
    {
        string dir = Directory.CreateTempSubdirectory("kolechko-transfer-").FullName;
        try
        {
            var data = new byte[150000];
            Random.Shared.NextBytes(data);
            var hash = Convert.ToHexString(SHA256.HashData(data));
            var uri = new Uri($"https://github.com/example/kolechko/releases/download/v1.0.0/{asset}");
            var update = new KolechkoUpdate(new Version(1, 0, 0), uri, hash, data.Length);
            using var client = new HttpClient(new Stub(request => request.RequestUri == uri
                ? new(HttpStatusCode.Found) { Headers = { Location = new Uri("https://release-assets.githubusercontent.com/sample") } }
                : new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) }));
            var percents = new List<int>();
            var progress = new Counter(percents.Add);
            string abandoned = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".part");
            string other = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".part");
            File.WriteAllText(abandoned, "interrupted");
            File.SetLastWriteTimeUtc(abandoned, DateTime.UtcNow.AddDays(-2));
            File.WriteAllText(other, "recent transfer");
            string saved = await InstallerDownload.FetchAsync(client, dir, update, progress, default);
            if (File.Exists(abandoned) || !File.Exists(other))
                throw new Exception("Cleanup must only discard abandoned download fragments.");
            File.Delete(other);
            if (!File.ReadAllBytes(saved).SequenceEqual(data) || percents.Count == 0 || percents[^1] != 100)
                throw new Exception("Verified installer must be complete before handoff.");
            if (OperatingSystem.IsWindows() && !File.ReadAllText(saved + ":Zone.Identifier").Contains("ZoneId=3"))
                throw new Exception("Windows download lost its Internet origin.");
            File.WriteAllBytes(saved, data.AsSpan(0, data.Length - 1).ToArray());
            await Expect<InvalidDataException>(() => InstallerDownload.OpenAsync(saved, update, default));
            var tampered = (byte[])data.Clone();
            tampered[0] ^= 1;
            File.WriteAllBytes(saved, tampered);
            await Expect<InvalidDataException>(() => InstallerDownload.OpenAsync(saved, update, default));
            File.Delete(saved);
            await Expect<InvalidDataException>(() => InstallerDownload.FetchAsync(client, dir,
                update with { Sha256 = new string('a', 64) }, progress, default));
            await Expect<InvalidDataException>(() => InstallerDownload.FetchAsync(client, dir,
                update with { Size = data.Length + 1 }, progress, default));
            using var cancellation = new CancellationTokenSource();
            await Expect<OperationCanceledException>(() => InstallerDownload.FetchAsync(client, dir, update,
                new Counter(_ => cancellation.Cancel()), cancellation.Token));
            using var foreign = new HttpClient(new Stub(_ => new(HttpStatusCode.Found)
                { Headers = { Location = new Uri("https://example.invalid/installer.exe") } }));
            await Expect<IOException>(() => InstallerDownload.FetchAsync(foreign, dir, update, progress, default));
            if (Directory.EnumerateFileSystemEntries(dir).Any())
                throw new Exception("Failed or cancelled downloads must leave no installer or partial file.");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    private static async Task Expect<T>(Func<Task> run) where T : Exception
    {
        try { await run(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }
}
