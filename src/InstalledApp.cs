using Microsoft.Win32;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace UnistallApp;

internal enum AppKind { Desktop, Store }

internal sealed class InstalledApp
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Version { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string InstallLocation { get; init; } = "";
    public string UninstallCommand { get; init; } = "";
    public string PackageFullName { get; init; } = "";
    public string PackageName { get; init; } = "";
    public string RegistryKeyPath { get; init; } = "";
    public AppKind Kind { get; init; }
    public bool IsProtected { get; init; }
    public string ProtectionReason { get; init; } = "";

    public bool CanUninstall => !IsProtected && (Kind == AppKind.Store || UninstallCommandParser.TryParse(UninstallCommand, InstallLocation, out _, out _));

    public string Status => IsProtected ? "Protégée" : CanUninstall ? "Prête" : "Désinstalleur indisponible";

    public string Advice => IsProtected
        ? "À conserver — " + ProtectionReason
        : CanUninstall
            ? "Désinstallable si tu ne l’utilises plus ; vérifie l’éditeur et tes dépendances."
            : "À vérifier — ne supprime pas son dossier manuellement sans désinstalleur reconnu.";
}

internal sealed record ScanResult(List<InstalledApp> Apps, string? Note);

internal static class ApplicationScanner
{
    private const string UninstallSubkey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

    public static async Task<ScanResult> ScanAsync(CancellationToken cancellationToken = default)
    {
        var desktop = await Task.Run(ReadDesktopApps, cancellationToken);
        var (store, note) = await ReadStoreAppsAsync(cancellationToken);
        var apps = desktop.Concat(store)
            .GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new ScanResult(apps, note);
    }

    private static List<InstalledApp> ReadDesktopApps()
    {
        var result = new List<InstalledApp>();
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(UninstallSubkey, writable: false);
                if (uninstall is null) continue;

                foreach (var keyName in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using var key = uninstall.OpenSubKey(keyName, writable: false);
                        if (key is null) continue;
                        var name = ReadString(key, "DisplayName").Trim();
                        if (name.Length == 0) continue;

                        var version = ReadString(key, "DisplayVersion");
                        var publisher = ReadString(key, "Publisher");
                        var location = ReadString(key, "InstallLocation");
                        var command = ReadString(key, "UninstallString");
                        var systemComponent = ReadInt(key, "SystemComponent") == 1;
                        var releaseType = ReadString(key, "ReleaseType");
                        var sharedRuntime = IsSharedRuntime(name);
                        var protectedByWindows = systemComponent || IsWindowsUpdate(releaseType, name) || sharedRuntime;
                        var reason = systemComponent
                            ? "Windows marque cette entrée comme composant système."
                            : IsWindowsUpdate(releaseType, name)
                                ? "Cette entrée ressemble à une mise à jour ou un correctif Windows."
                                : sharedRuntime
                                    ? "Ce runtime peut être partagé par plusieurs applications."
                                : "";

                        result.Add(new InstalledApp
                        {
                            Id = $"desktop|{hive}|{keyName}|{name}|{version}",
                            Name = name,
                            Version = version,
                            Publisher = publisher,
                            InstallLocation = location,
                            UninstallCommand = command,
                            RegistryKeyPath = $"{hive}\\{UninstallSubkey}\\{keyName}",
                            Kind = AppKind.Desktop,
                            IsProtected = protectedByWindows,
                            ProtectionReason = reason
                        });
                    }
                    catch { /* Une entrée abîmée n'empêche pas le scan des autres. */ }
                }
            }
            catch { /* Une vue de registre indisponible est simplement ignorée. */ }
        }
        return result;
    }

    private static async Task<(List<InstalledApp> Apps, string? Note)> ReadStoreAppsAsync(CancellationToken cancellationToken)
    {
        var apps = new List<InstalledApp>();
        try
        {
            var ps = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            if (!File.Exists(ps)) return (apps, "PowerShell est indisponible : les applications du Microsoft Store n’ont pas pu être lues.");
            const string script = "$items = @(Get-AppxPackage -PackageTypeFilter Main | Where-Object { -not $_.IsResourcePackage } | Select-Object Name,PackageFullName,Publisher,NonRemovable,IsFramework,InstallLocation); ConvertTo-Json -InputObject $items -Compress";
            var output = await RunPowerShellAsync(ps, script, cancellationToken);
            if (string.IsNullOrWhiteSpace(output)) return (apps, null);
            using var document = JsonDocument.Parse(output);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object) AddStorePackage(root, apps);
            else if (root.ValueKind == JsonValueKind.Array)
                foreach (var item in root.EnumerateArray()) AddStorePackage(item, apps);
            return (apps, null);
        }
        catch
        {
            return (apps, "Le scan des applications Microsoft Store a échoué ; les applications de bureau restent disponibles.");
        }
    }

    private static void AddStorePackage(JsonElement item, List<InstalledApp> apps)
    {
        var name = JsonString(item, "Name");
        var fullName = JsonString(item, "PackageFullName");
        if (name.Length == 0 || fullName.Length == 0) return;
        var publisher = JsonString(item, "Publisher");
        var installLocation = JsonString(item, "InstallLocation");
        var nonRemovable = JsonBoolean(item, "NonRemovable");
        var framework = JsonBoolean(item, "IsFramework");
        var systemPackage = name.Equals("Microsoft.WindowsStore", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.Windows.ShellExperienceHost", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.Windows.StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("MicrosoftWindows.Client.CBS", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("MicrosoftWindows.Client.Core", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.AAD.BrokerPlugin", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.Windows.CloudExperienceHost", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.Windows.Search", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.LockApp", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.SecHealthUI", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.VCLibs", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft.NET.Native", StringComparison.OrdinalIgnoreCase);
        var protectedPackage = nonRemovable || framework || systemPackage;
        var reason = nonRemovable ? "Windows indique que ce package ne peut pas être retiré."
            : framework ? "Ce package est un composant partagé utilisé par d’autres applications."
            : systemPackage ? "Ce package fait partie des composants Windows protégés."
            : "";

        apps.Add(new InstalledApp
        {
            Id = "store|" + fullName,
            Name = name,
            Version = fullName.Split('_').Skip(1).FirstOrDefault() ?? "",
            Publisher = publisher,
            InstallLocation = installLocation,
            PackageFullName = fullName,
            PackageName = name,
            Kind = AppKind.Store,
            IsProtected = protectedPackage,
            ProtectionReason = reason
        });
    }

    public static async Task UninstallStoreAppAsync(InstalledApp app, CancellationToken cancellationToken = default)
    {
        var ps = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(ps)) throw new InvalidOperationException("PowerShell est indisponible.");
        var fullName = EscapePowerShellSingleQuoted(app.PackageFullName);
        var script = $"$p = Get-AppxPackage -PackageTypeFilter Main | Where-Object {{ $_.PackageFullName -eq '{fullName}' -and -not $_.NonRemovable -and -not $_.IsFramework -and -not $_.IsResourcePackage }}; if (-not $p) {{ throw 'Package introuvable ou protégé.' }}; Remove-AppxPackage -Package $p.PackageFullName -ErrorAction Stop";
        await RunPowerShellAsync(ps, script, cancellationToken);
    }

    private static async Task<string> RunPowerShellAsync(string executable, string script, CancellationToken cancellationToken)
    {
        var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            Arguments = "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + encoded,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Impossible de démarrer PowerShell.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        if (process.ExitCode != 0 && !string.IsNullOrWhiteSpace(stderr))
            throw new InvalidOperationException(stderr.Trim());
        return stdout.Trim();
    }

    private static bool IsWindowsUpdate(string releaseType, string name) =>
        !string.IsNullOrWhiteSpace(releaseType)
        || name.StartsWith("Security Update for Microsoft Windows", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Update for Microsoft Windows", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Hotfix for Microsoft Windows", StringComparison.OrdinalIgnoreCase);

    private static bool IsSharedRuntime(string name) =>
        name.StartsWith("Microsoft Visual C++", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Microsoft .NET Runtime", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Microsoft .NET Desktop Runtime", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Microsoft Edge WebView2 Runtime", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Windows App Runtime", StringComparison.OrdinalIgnoreCase);

    private static string ReadString(RegistryKey key, string name)
    {
        try { return Convert.ToString(key.GetValue(name), System.Globalization.CultureInfo.InvariantCulture) ?? ""; }
        catch { return ""; }
    }

    private static int ReadInt(RegistryKey key, string name)
    {
        try { return Convert.ToInt32(key.GetValue(name), System.Globalization.CultureInfo.InvariantCulture); }
        catch { return 0; }
    }

    private static string JsonString(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static bool JsonBoolean(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string EscapePowerShellSingleQuoted(string value) => value.Replace("'", "''", StringComparison.Ordinal);
}

internal static class UninstallCommandParser
{
    private static readonly HashSet<string> BlockedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe", "rundll32.exe",
        "regsvr32.exe", "mshta.exe", "bash.exe", "sh.exe"
    };

    public static bool TryParse(string command, string installLocation, out string fileName, out string arguments)
    {
        fileName = "";
        arguments = "";
        command = command.Trim();
        if (command.Length == 0) return false;

        if (command.StartsWith('"'))
        {
            var endQuote = command.IndexOf('"', 1);
            if (endQuote <= 1) return false;
            fileName = command[1..endQuote];
            arguments = command[(endQuote + 1)..].Trim();
        }
        else
        {
            var match = Regex.Match(command, @"^(?<file>.*?\.exe)(?:\s+(?<args>.*))?$", RegexOptions.IgnoreCase);
            if (!match.Success) return false;
            fileName = match.Groups["file"].Value.Trim();
            arguments = match.Groups["args"].Success ? match.Groups["args"].Value.Trim() : "";
        }

        if (BlockedHosts.Contains(Path.GetFileName(fileName))) return false;
        if (Path.GetFileName(fileName).Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase))
        {
            var systemMsi = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
            if (File.Exists(systemMsi)) fileName = systemMsi;
            arguments = Regex.Replace(arguments, @"(?i)(^|\s)/I(?=\s*\{[0-9a-f-]{36}\})", "$1/X");
            return true;
        }

        if (!Path.IsPathRooted(fileName) && !string.IsNullOrWhiteSpace(installLocation))
        {
            var candidate = Path.Combine(installLocation, fileName);
            if (File.Exists(candidate)) fileName = candidate;
        }
        return File.Exists(fileName);
    }
}
