using System.IO.Enumeration;
using System.Security;

namespace UnistallApp;

internal sealed record CacheTarget(
    string Id,
    string Name,
    string Path,
    string Description,
    bool SelectedByDefault = true,
    string SearchPattern = "*");

internal sealed record CacheScanItem(CacheTarget Target, long SizeBytes, long FileCount, int ErrorCount);

internal sealed record CacheCleanupResult(long FreedBytes, int DeletedFiles, int SkippedFiles, List<string> Errors);

internal static class CacheCatalog
{
    internal static IReadOnlyList<CacheTarget> GetTargets()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var targets = new List<CacheTarget>
        {
            new("user-temp", "Fichiers temporaires utilisateur", Path.GetTempPath(),
                "Fichiers temporaires du compte actuel. Les fichiers encore utilisés sont conservés."),
            new("windows-temp", "Fichiers temporaires Windows", Path.Combine(windows, "Temp"),
                "Peut nécessiter les droits administrateur. Aucun service n’est arrêté.", SelectedByDefault: false),
            new("inet-cache", "Cache Internet Windows", Path.Combine(local, "Microsoft", "Windows", "INetCache"),
                "Cache des composants Internet de Windows, hors cookies et mots de passe."),
            new("thumbnails", "Miniatures Windows", Path.Combine(local, "Microsoft", "Windows", "Explorer"),
                "Uniquement les fichiers thumbcache ; l’historique et les réglages ne sont pas visés.", SearchPattern: "thumbcache_*.db"),
            new("shader-cache", "Cache de shaders DirectX", Path.Combine(local, "D3DSCache"),
                "Les shaders seront recréés si nécessaire, ce qui peut ralentir le premier lancement d’un jeu."),
            new("crash-dumps", "Rapports de plantage utilisateur", Path.Combine(local, "CrashDumps"),
                "Images mémoire de diagnostic. Conserve-les si tu analyses actuellement un plantage."),
            new("wer-user", "Rapports d’erreurs utilisateur", Path.Combine(local, "Microsoft", "Windows", "WER", "ReportArchive"),
                "Anciens rapports d’erreurs archivés pour le compte actuel."),
            new("wer-system", "Rapports d’erreurs Windows", Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportArchive"),
                "Anciens rapports partagés ; certains peuvent nécessiter les droits administrateur.", SelectedByDefault: false)
        };

        AddBrowserTargets(targets, local, "chrome", "Google Chrome", Path.Combine("Google", "Chrome", "User Data", "Default"));
        AddBrowserTargets(targets, local, "edge", "Microsoft Edge", Path.Combine("Microsoft", "Edge", "User Data", "Default"));
        return targets;
    }

    internal static bool IsKnownCachePath(string path, bool isDirectory) => GetTargets().Any(target =>
    {
        if (string.IsNullOrWhiteSpace(target.Path) || !PathAdvisor.IsWithin(path, target.Path)) return false;
        if (target.SearchPattern == "*") return true;
        return !isDirectory && FileSystemName.MatchesSimpleExpression(target.SearchPattern, Path.GetFileName(path));
    });

    internal static CacheTarget? Find(string id) => GetTargets().FirstOrDefault(target => target.Id == id);

    private static void AddBrowserTargets(List<CacheTarget> targets, string local, string id, string name, string relativeRoot)
    {
        var root = Path.Combine(local, relativeRoot);
        targets.Add(new(id + "-cache", name + " — cache HTTP", Path.Combine(root, "Cache", "Cache_Data"),
            "Cache web uniquement : aucun mot de passe, cookie, favori ou historique n’est ciblé."));
        targets.Add(new(id + "-code-cache", name + " — cache de code", Path.Combine(root, "Code Cache"),
            "Cache de code du navigateur. Ferme le navigateur pour libérer davantage de fichiers."));
        targets.Add(new(id + "-gpu-cache", name + " — cache graphique", Path.Combine(root, "GPUCache"),
            "Cache graphique recréé automatiquement par le navigateur."));
    }
}

internal static class CacheCleaner
{
    internal static async Task<IReadOnlyList<CacheScanItem>> ScanAsync(IEnumerable<CacheTarget> targets, CancellationToken cancellationToken)
    {
        return await Task.Run(() => targets.Select(target => Measure(target, cancellationToken)).ToList(), cancellationToken);
    }

    internal static async Task<CacheCleanupResult> CleanAsync(IEnumerable<string> targetIds, CancellationToken cancellationToken)
    {
        var selected = targetIds.Select(CacheCatalog.Find).Where(target => target is not null).Cast<CacheTarget>().ToList();
        return await Task.Run(() => Clean(selected, cancellationToken), cancellationToken);
    }

    private static CacheScanItem Measure(CacheTarget target, CancellationToken cancellationToken)
    {
        long bytes = 0;
        long count = 0;
        var errors = 0;
        if (!Directory.Exists(target.Path) || IsReparsePoint(target.Path)) return new(target, 0, 0, 0);

        foreach (var file in EnumerateFiles(target, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var info = new FileInfo(file);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                bytes += info.Length;
                count++;
            }
            catch (Exception ex) when (IsFileAccessError(ex)) { errors++; }
        }
        return new(target, bytes, count, errors);
    }

    private static CacheCleanupResult Clean(IEnumerable<CacheTarget> targets, CancellationToken cancellationToken)
    {
        long freed = 0;
        var deleted = 0;
        var skipped = 0;
        var errors = new List<string>();

        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(target.Path) || IsReparsePoint(target.Path))
            {
                skipped++;
                errors.Add($"Emplacement ignoré pour sécurité : {target.Path}");
                continue;
            }

            foreach (var file in EnumerateFiles(target, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (!PathAdvisor.IsWithin(file, target.Path) || IsReparsePoint(file)) { skipped++; continue; }
                    var info = new FileInfo(file);
                    var length = info.Exists ? info.Length : 0;
                    info.IsReadOnly = false;
                    info.Delete();
                    freed += length;
                    deleted++;
                }
                catch (Exception ex) when (IsFileAccessError(ex))
                {
                    skipped++;
                    if (errors.Count < 12) errors.Add($"{Path.GetFileName(file)} : {ex.Message}");
                }
            }

            if (target.SearchPattern == "*") DeleteEmptyDirectories(target.Path, cancellationToken, errors);
        }
        return new(freed, deleted, skipped, errors);
    }

    private static IEnumerable<string> EnumerateFiles(CacheTarget target, CancellationToken cancellationToken)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            MatchType = MatchType.Win32,
            ReturnSpecialDirectories = false
        };
        IEnumerator<string>? enumerator = null;
        try { enumerator = Directory.EnumerateFiles(target.Path, target.SearchPattern, options).GetEnumerator(); }
        catch (Exception ex) when (IsFileAccessError(ex)) { yield break; }

        if (enumerator is null) yield break;
        using (enumerator)
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string? current = null;
                try
                {
                    if (!enumerator.MoveNext()) yield break;
                    current = enumerator.Current;
                }
                catch (Exception ex) when (IsFileAccessError(ex)) { yield break; }
                if (current is not null) yield return current;
            }
        }
    }

    private static void DeleteEmptyDirectories(string root, CancellationToken cancellationToken, List<string> errors)
    {
        var directories = new List<string>();
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            directories.AddRange(Directory.EnumerateDirectories(root, "*", options));
        }
        catch (Exception ex) when (IsFileAccessError(ex)) { return; }

        foreach (var directory in directories.OrderByDescending(path => path.Length))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!PathAdvisor.IsWithin(directory, root) || directory.Equals(root, StringComparison.OrdinalIgnoreCase) || IsReparsePoint(directory)) continue;
                if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory, false);
            }
            catch (Exception ex) when (IsFileAccessError(ex))
            {
                if (errors.Count < 12) errors.Add($"Dossier conservé : {directory}");
            }
        }
    }

    private static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch { return true; }
    }

    private static bool IsFileAccessError(Exception ex) => ex is UnauthorizedAccessException or IOException or SecurityException
        or NotSupportedException or FileNotFoundException or DirectoryNotFoundException;
}
