using Microsoft.Win32;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace UnistallApp;

internal enum DefenderScanKind { Quick, Full, Custom, SignatureUpdate }

internal sealed record DefenderStatus(
    bool EngineAvailable,
    bool? AntivirusEnabled,
    bool? RealTimeProtection,
    string SignatureVersion,
    string SignatureUpdated,
    string Message);

internal static class DefenderService
{
    internal static async Task<DefenderStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var engine = FindEngine();
        if (engine is null)
            return new(false, null, null, "", "", "Microsoft Defender n’a pas été trouvé. Installe ou active une solution antivirus avant d’utiliser cette fonction.");

        try
        {
            const string script = "$s = Get-MpComputerStatus -ErrorAction Stop; [pscustomobject]@{ AntivirusEnabled = [bool]$s.AntivirusEnabled; RealTimeProtection = [bool]$s.RealTimeProtectionEnabled; SignatureVersion = [string]$s.AntivirusSignatureVersion; SignatureUpdated = [string]$s.AntivirusSignatureLastUpdated } | ConvertTo-Json -Compress";
            var output = await RunPowerShellAsync(script, cancellationToken);
            using var json = JsonDocument.Parse(output);
            var root = json.RootElement;
            var enabled = JsonBoolean(root, "AntivirusEnabled");
            var realTime = JsonBoolean(root, "RealTimeProtection");
            var version = JsonString(root, "SignatureVersion");
            var updated = JsonString(root, "SignatureUpdated");
            var message = realTime == true ? "Moteur Defender disponible et protection en temps réel active."
                : "Moteur Defender disponible, mais la protection en temps réel semble désactivée.";
            return new(true, enabled, realTime, version, updated, message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(true, null, null, "", "", "Defender est présent, mais son état détaillé est illisible : " + ex.Message);
        }
    }

    internal static async Task<int> RunAsync(DefenderScanKind kind, string? path, bool scanOnly,
        Action<string> output, CancellationToken cancellationToken)
    {
        var engine = FindEngine() ?? throw new InvalidOperationException("Microsoft Defender est introuvable sur ce PC.");
        if (kind == DefenderScanKind.Custom && (string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path))))
            throw new InvalidOperationException("Le fichier ou dossier à analyser n’existe pas.");

        var startInfo = new ProcessStartInfo
        {
            FileName = engine,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        if (kind == DefenderScanKind.SignatureUpdate)
        {
            startInfo.ArgumentList.Add("-SignatureUpdate");
        }
        else
        {
            startInfo.ArgumentList.Add("-Scan");
            startInfo.ArgumentList.Add("-ScanType");
            startInfo.ArgumentList.Add(kind == DefenderScanKind.Quick ? "1" : kind == DefenderScanKind.Full ? "2" : "3");
            if (kind == DefenderScanKind.Custom)
            {
                startInfo.ArgumentList.Add("-File");
                startInfo.ArgumentList.Add(path!);
            }
            if (scanOnly && kind == DefenderScanKind.Custom) startInfo.ArgumentList.Add("-DisableRemediation");
        }

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) output(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) output(e.Data); };
        if (!process.Start()) throw new InvalidOperationException("Impossible de démarrer Microsoft Defender.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                if (kind is DefenderScanKind.Quick or DefenderScanKind.Full)
                {
                    var cancelInfo = new ProcessStartInfo { FileName = engine, Arguments = "-Cancel", UseShellExecute = false, CreateNoWindow = true };
                    using var cancel = Process.Start(cancelInfo);
                    cancel?.WaitForExit(4000);
                }
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch { }
        });
        await process.WaitForExitAsync(cancellationToken);
        process.WaitForExit();
        process.CancelOutputRead();
        process.CancelErrorRead();
        return process.ExitCode;
    }

    private static string? FindEngine()
    {
        var candidates = new List<string>();
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows Defender", writable: false);
            var install = Convert.ToString(key?.GetValue("InstallLocation")) ?? "";
            if (install.Length > 0) candidates.Add(Path.Combine(install, "MpCmdRun.exe"));
        }
        catch { }

        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe"));
        try
        {
            var platform = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows Defender", "Platform");
            if (Directory.Exists(platform))
                candidates.AddRange(Directory.EnumerateDirectories(platform).OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase)
                    .Select(path => Path.Combine(path, "MpCmdRun.exe")));
        }
        catch { }
        return candidates.FirstOrDefault(File.Exists);
    }

    private static async Task<string> RunPowerShellAsync(string script, CancellationToken cancellationToken)
    {
        var executable = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(executable)) throw new InvalidOperationException("PowerShell est indisponible.");
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            Arguments = "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + encoded,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Impossible d’interroger Defender.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        if (process.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr) ? "État Defender indisponible." : stderr.Trim());
        return stdout.Trim();
    }

    private static string JsonString(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static bool? JsonBoolean(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;
}
