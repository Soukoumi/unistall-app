using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace UnistallApp;

internal sealed record AppUpdate(
    Version Version,
    string Tag,
    string Notes,
    long SizeBytes,
    string DownloadUrl,
    string? ChecksumUrl,
    string? ExpectedSha256)
{
    internal bool IsNewerThanCurrent() => UpdateService.CompareVersions(Version, UpdateService.CurrentVersion) > 0;
}

internal static class UpdateService
{
    private const string LatestReleaseUrl = "https://api.github.com/repos/Soukoumi/unistall-app/releases/latest";
    private const long MaximumDownloadBytes = 512L * 1024 * 1024;
    private static readonly HttpClient Client = CreateClient();

    internal static Version CurrentVersion => Assembly.GetExecutingAssembly().GetName().Version ?? new Version(2, 0, 0);

    internal static string CurrentVersionLabel
    {
        get
        {
            var version = CurrentVersion;
            return version.Revision > 0 ? version.ToString(4) : version.ToString(3);
        }
    }

    internal static async Task<AppUpdate?> GetLatestAsync(CancellationToken cancellationToken)
    {
        using var response = await Client.GetAsync(LatestReleaseUrl, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"GitHub n’a pas pu fournir la dernière release (HTTP {(int)response.StatusCode}).");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;
        var tag = JsonString(root, "tag_name");
        if (!TryParseVersion(tag, out var version)) return null;
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;

        string? download = null;
        string? checksum = null;
        string? expectedSha256 = null;
        long size = 0;
        foreach (var asset in assets.EnumerateArray())
        {
            var name = JsonString(asset, "name");
            if (name.Equals("Unistall.exe", StringComparison.OrdinalIgnoreCase))
            {
                download = JsonString(asset, "browser_download_url");
                size = JsonInt64(asset, "size");
                var digest = JsonString(asset, "digest");
                if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Length == 71)
                    expectedSha256 = digest[7..].ToUpperInvariant();
            }
            else if (name.Equals("Unistall.exe.sha256", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
            {
                checksum = JsonString(asset, "browser_download_url");
            }
        }
        if (string.IsNullOrWhiteSpace(download)) return null;
        ValidateGitHubDownload(download);
        if (checksum is not null) ValidateGitHubDownload(checksum);
        return new(version, tag, JsonString(root, "body"), size, download, checksum, expectedSha256);
    }

    internal static async Task<string> DownloadAsync(AppUpdate update, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        ValidateGitHubDownload(update.DownloadUrl);
        if (update.SizeBytes > MaximumDownloadBytes)
            throw new InvalidOperationException("La release dépasse la taille maximale autorisée de 512 Mo.");

        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Unistall", "Updates", update.Version.ToString());
        Directory.CreateDirectory(directory);
        var finalPath = Path.Combine(directory, "Unistall.exe");
        var partialPath = finalPath + ".download";
        try
        {
            using (var response = await Client.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException($"Le téléchargement a échoué (HTTP {(int)response.StatusCode}).");
                var total = response.Content.Headers.ContentLength ?? update.SizeBytes;
                if (total > MaximumDownloadBytes)
                    throw new InvalidOperationException("Le fichier téléchargé dépasse la taille maximale autorisée.");
                await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var output = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                var buffer = new byte[81920];
                long readTotal = 0;
                while (true)
                {
                    var read = await input.ReadAsync(buffer, cancellationToken);
                    if (read == 0) break;
                    readTotal += read;
                    if (readTotal > MaximumDownloadBytes)
                        throw new InvalidOperationException("Le téléchargement a dépassé la taille maximale autorisée.");
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    if (total > 0) progress?.Report((int)Math.Clamp(readTotal * 100d / total, 0, 99));
                }
            }

            await ValidateExecutableAsync(partialPath, cancellationToken);
            var expectedSha256 = update.ExpectedSha256;
            if (expectedSha256 is null && update.ChecksumUrl is not null)
                expectedSha256 = await DownloadExpectedChecksumAsync(update.ChecksumUrl, cancellationToken);
            if (expectedSha256 is not null)
            {
                var actual = await ComputeSha256Async(partialPath, cancellationToken);
                if (!expectedSha256.Equals(actual, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Le contrôle SHA-256 a échoué. La mise à jour a été supprimée et rien n’a été installé.");
            }
            File.Move(partialPath, finalPath, overwrite: true);
            progress?.Report(100);
            return finalPath;
        }
        catch
        {
            try { if (File.Exists(partialPath)) File.Delete(partialPath); } catch { }
            throw;
        }
    }

    internal static int CompareVersions(Version left, Version right)
    {
        var comparison = left.Major.CompareTo(right.Major);
        if (comparison != 0) return comparison;
        comparison = left.Minor.CompareTo(right.Minor);
        if (comparison != 0) return comparison;
        comparison = Math.Max(0, left.Build).CompareTo(Math.Max(0, right.Build));
        if (comparison != 0) return comparison;
        return Math.Max(0, left.Revision).CompareTo(Math.Max(0, right.Revision));
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Unistall-Updater/2.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        client.Timeout = TimeSpan.FromMinutes(10);
        return client;
    }

    private static bool TryParseVersion(string tag, out Version version)
    {
        var value = tag.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        return Version.TryParse(value, out version!);
    }

    private static void ValidateGitHubDownload(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("L’adresse de téléchargement ne pointe pas vers une release GitHub HTTPS valide.");
    }

    private static async Task<string> DownloadExpectedChecksumAsync(string url, CancellationToken cancellationToken)
    {
        var text = await Client.GetStringAsync(url, cancellationToken);
        var match = Regex.Match(text, @"(?i)\b[0-9a-f]{64}\b");
        if (!match.Success) throw new InvalidOperationException("Le fichier SHA-256 de la release est illisible. Installation annulée.");
        return match.Value.ToUpperInvariant();
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }

    private static async Task ValidateExecutableAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 2, true);
        var header = new byte[2];
        var read = await stream.ReadAsync(header, cancellationToken);
        if (read != 2 || header[0] != (byte)'M' || header[1] != (byte)'Z')
            throw new InvalidOperationException("Le fichier téléchargé n’est pas un exécutable Windows valide. Installation annulée.");
    }

    private static string JsonString(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static long JsonInt64(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : 0;
}

internal static class UpdateInstaller
{
    internal static void LaunchAndRestart(string downloadedFile)
    {
        var target = Environment.ProcessPath ?? throw new InvalidOperationException("Impossible de déterminer l’emplacement de l’application.");
        if (!File.Exists(downloadedFile)) throw new InvalidOperationException("Le téléchargement de la mise à jour est introuvable.");
        if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La mise à jour automatique fonctionne uniquement avec l’exécutable Unistall publié.");
        if (!File.Exists(target)) throw new InvalidOperationException("L’exécutable actuel est introuvable.");

        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(powershell)) throw new InvalidOperationException("PowerShell est nécessaire pour terminer la mise à jour.");
        var requiresElevation = !CanWriteToDirectory(Path.GetDirectoryName(target)!);
        var script = BuildScript(downloadedFile, target, Environment.ProcessId, requiresElevation);
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var startInfo = new ProcessStartInfo
        {
            FileName = powershell,
            Arguments = "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + encoded,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        if (requiresElevation)
        {
            startInfo.UseShellExecute = true;
            startInfo.Verb = "runas";
        }
        else
        {
            startInfo.UseShellExecute = false;
            startInfo.CreateNoWindow = true;
        }
        _ = Process.Start(startInfo) ?? throw new InvalidOperationException("Impossible de démarrer l’assistant de mise à jour.");
    }

    private static string BuildScript(string source, string target, int processId, bool elevated)
    {
        var sourceLiteral = PowerShellLiteral(source);
        var targetLiteral = PowerShellLiteral(target);
        var startCommand = elevated
            ? "Start-Process -FilePath 'explorer.exe' -ArgumentList ('\\\"' + $target + '\\\"')"
            : "Start-Process -FilePath $target";
        return "$ErrorActionPreference = 'Stop'; " +
            "$source = " + sourceLiteral + "; $target = " + targetLiteral + "; $backup = $target + '.old'; " +
            "Wait-Process -Id " + processId.ToString(CultureInfo.InvariantCulture) + " -Timeout 90 -ErrorAction SilentlyContinue; " +
            "try { " +
                "$installed = $false; " +
                "for ($attempt = 0; $attempt -lt 45; $attempt++) { " +
                    "try { if (Test-Path -LiteralPath $target) { Copy-Item -LiteralPath $target -Destination $backup -Force }; " +
                        "Copy-Item -LiteralPath $source -Destination $target -Force; $installed = $true; break } " +
                    "catch { Start-Sleep -Seconds 1 } " +
                "} " +
                "if (-not $installed) { throw 'Le fichier est resté verrouillé ou inaccessible.' }; " +
                startCommand + "; " +
                "Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue; " +
                "Remove-Item -LiteralPath $source -Force -ErrorAction SilentlyContinue " +
            "} catch { " +
                "try { if (Test-Path -LiteralPath $backup) { Copy-Item -LiteralPath $backup -Destination $target -Force } } catch {}; " +
                "Add-Type -AssemblyName System.Windows.Forms; " +
                "[System.Windows.Forms.MessageBox]::Show('La mise à jour a échoué : ' + $_.Exception.Message + [Environment]::NewLine + 'L’ancienne version a été restaurée.', 'Unistall — Mise à jour') " +
            "}";
    }

    private static bool CanWriteToDirectory(string directory)
    {
        var probe = Path.Combine(directory, ".unistall-update-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(probe, "test", Encoding.UTF8);
            File.Delete(probe);
            return true;
        }
        catch
        {
            try { if (File.Exists(probe)) File.Delete(probe); } catch { }
            return false;
        }
    }

    private static string PowerShellLiteral(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}
