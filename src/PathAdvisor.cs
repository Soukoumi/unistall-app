namespace UnistallApp;

internal enum PathImportance
{
    Critique,
    Personnel,
    Application,
    Important,
    Cache,
    AVérifier
}

internal readonly record struct PathAssessment(PathImportance Importance, string Label, string Explanation)
{
    internal Color Color => Importance switch
    {
        PathImportance.Critique => UiTheme.Danger,
        PathImportance.Personnel => Color.FromArgb(118, 178, 255),
        PathImportance.Cache => UiTheme.Success,
        PathImportance.Application or PathImportance.Important => UiTheme.Warning,
        _ => UiTheme.TextMuted
    };
}

internal static class PathAdvisor
{
    internal static PathAssessment Assess(string path, bool isDirectory)
    {
        string full;
        try { full = Path.GetFullPath(path).Trim().TrimEnd(Path.DirectorySeparatorChar); }
        catch { return new(PathImportance.AVérifier, "À vérifier", "Le chemin n’a pas pu être normalisé."); }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var system = Environment.SystemDirectory;
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (CacheCatalog.IsKnownCachePath(full, isDirectory))
            return new(PathImportance.Cache, "Cache nettoyable", "Emplacement reconnu dans l’onglet Nettoyage. Les fichiers utilisés seront ignorés.");

        var root = Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar) ?? "";
        if (full.Equals(root, StringComparison.OrdinalIgnoreCase))
            return new(PathImportance.Critique, "Racine du lecteur", "Ne jamais supprimer la racine d’un lecteur ou son contenu global.");

        if (IsWithin(full, windows) || IsWithin(full, system) || IsWithin(full, Path.Combine(windows, "Boot")) ||
            IsWithin(full, Path.Combine(windows, "WinSxS")) || IsWithin(full, Path.Combine(windows, "Servicing")))
            return new(PathImportance.Critique, "Critique Windows", "Composant du système d’exploitation : ne pas supprimer manuellement.");

        if (IsWithin(full, Path.Combine(programData, "Microsoft", "Windows", "SystemData")) ||
            full.Equals(programData, StringComparison.OrdinalIgnoreCase))
            return new(PathImportance.Critique, "Critique Windows", "Données système partagées : ne pas supprimer manuellement.");

        foreach (var personal in PersonalRoots(user))
        {
            if (IsWithin(full, personal))
                return new(PathImportance.Personnel, "Données personnelles", "Peut contenir des documents, sauvegardes ou créations : à conserver sauf certitude.");
        }

        if (IsWithin(full, programFiles) || IsWithin(full, programFilesX86))
            return new(PathImportance.Application, "Application installée", "Passe par le désinstalleur de l’application plutôt que par une suppression manuelle.");

        if (IsWithin(full, local) || IsWithin(full, roaming) || IsWithin(full, Path.Combine(user, "AppData", "LocalLow")))
            return new(PathImportance.Important, "Données d’application", "Peut contenir des réglages, comptes ou sauvegardes. Ne pas supprimer sans connaître l’application.");

        if (IsWithin(full, programData))
            return new(PathImportance.Application, "Données partagées", "Données communes à des programmes : privilégie leur désinstalleur.");

        return new(PathImportance.AVérifier, isDirectory ? "À vérifier" : "Fichier à vérifier",
            "Unistall ne peut pas déterminer son utilité. Ce classement n’autorise aucune suppression.");
    }

    internal static bool IsWithin(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(root)) return false;
        try
        {
            var normalizedPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            return normalizedPath.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase)
                || normalizedPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static IEnumerable<string> PersonalRoots(string user)
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (!string.IsNullOrWhiteSpace(user))
        {
            yield return Path.Combine(user, "OneDrive");
            yield return Path.Combine(user, "Saved Games");
            yield return Path.Combine(user, "Sauvegardes");
        }
    }
}
