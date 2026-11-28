using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;

namespace Kolechko;

internal static class InstallerDownload
{
    private static readonly HttpClient Downloads = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    });

    internal static Task<string> FetchAsync(KolechkoUpdate update, IProgress<int> progress, CancellationToken cancellation)
    {
        var appData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData,
            System.Environment.SpecialFolderOption.Create);
        if (!Path.IsPathFullyQualified(appData)) throw new IOException("Недоступна папка данных пользователя.");
        return FetchAsync(Downloads, Path.Combine(appData, "Kolechko", "Updates"), update, progress, cancellation);
    }

    internal static async Task<string> FetchAsync(HttpClient client, string directory, KolechkoUpdate update,
        IProgress<int> progress, CancellationToken cancellation)
    {
        if (!update.CanDownload || !AllowedHost(update.Installer) || update.Installer.Host != "github.com")
            throw new InvalidDataException("GitHub не предоставил проверяемый установщик.");
        string name = update.Installer.Segments[^1];
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9.-]*\.(exe|pkg|deb)\z"))
            throw new InvalidDataException("Некорректное имя установщика.");

        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
            (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(directory) &
                (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0))
            throw new IOException("Требуется личная папка для обновлений.");
        RemoveAbandonedDownloads(directory);

        string destination = Path.Combine(directory, name);
        string partial = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".part");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            using var response = await GetAssetAsync(client, update.Installer, timeout.Token).ConfigureAwait(false);
            if (response.Content.Headers.ContentLength is long declared && declared != update.Size)
                throw new InvalidDataException("Размер файла отличается от указанного в выпуске.");
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long received = 0;
            int lastPercent = -1;
            byte[] buffer = new byte[81920];
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                buffer.Length, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                int count;
                while ((count = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) != 0)
                {
                    received += count;
                    if (received > update.Size) throw new InvalidDataException("Превышен размер файла из выпуска.");
                    sha.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
                    int percent = (int)(100 * received / update.Size);
                    if (percent != lastPercent) { progress.Report(percent); lastPercent = percent; }
                }
            }
            Verify(update, received, sha.GetHashAndReset());
            if (OperatingSystem.IsWindows())
            {
                // Preserve the Internet origin for Windows Attachment Manager and SmartScreen.
                await File.WriteAllTextAsync(partial + ":Zone.Identifier",
                    $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={update.Installer.AbsoluteUri}\r\n", timeout.Token).ConfigureAwait(false);
            }
            timeout.Token.ThrowIfCancellationRequested();
            File.Move(partial, destination, overwrite: true);
            return destination;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new IOException("Истекло время загрузки обновления.");
        }
        finally
        {
            File.Delete(partial);
        }
    }

    private static bool AllowedHost(Uri uri) =>
        uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        (uri.Host == "github.com" || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    private static void RemoveAbandonedDownloads(string directory)
    {
        // A forced exit may bypass the transfer's finally block. A live transfer
        // has a ten-minute deadline, so leave all recent files to their owners.
        var cutoff = DateTime.UtcNow.AddDays(-1);
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.part"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "N", out _)) continue;
            try
            {
                if (file.LastWriteTimeUtc < cutoff) file.Delete();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task<HttpResponseMessage> GetAssetAsync(HttpClient client, Uri location, CancellationToken cancellation)
    {
        for (int redirects = 0; redirects <= 5; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, location);
            request.Headers.UserAgent.ParseAdd("Kolechko-Updater/1");
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) ||
                    response.Headers.Location is not Uri target || !Uri.TryCreate(location, target, out var next) || !AllowedHost(next))
                    throw new IOException($"Не удалось получить установщик с GitHub (HTTP {(int)response.StatusCode}).");
                location = next;
            }
        }
        throw new IOException("Слишком много перенаправлений при загрузке с GitHub.");
    }

    private static void Verify(KolechkoUpdate update, long length, byte[] hash)
    {
        if (length != update.Size ||
            !CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(update.Sha256!)))
            throw new InvalidDataException("Содержимое файла отличается от выпуска GitHub. Загрузите его ещё раз.");
    }

    internal static async Task OpenAsync(string path, KolechkoUpdate update, CancellationToken cancellation)
    {
        if (!update.CanDownload) throw new InvalidDataException("Для файла отсутствует контрольная сумма.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
        if (file.Length != update.Size) throw new InvalidDataException("Установщик изменился после загрузки.");
        Verify(update, file.Length, await SHA256.HashDataAsync(file, cancellation).ConfigureAwait(false));
        cancellation.ThrowIfCancellationRequested();
        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "open" })?.Dispose();
            return;
        }

        var open = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "/usr/bin/open" : "xdg-open");
        open.ArgumentList.Add(path);
        using var process = Process.Start(open) ?? throw new IOException("Не удалось открыть установщик.");
        await process.WaitForExitAsync(cancellation).ConfigureAwait(false);
        if (process.ExitCode != 0) throw new IOException("В системе не удалось открыть установщик для этого файла.");
    }
}
