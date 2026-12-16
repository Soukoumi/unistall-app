using System.Diagnostics;
using System.Security;

namespace UnistallApp;

internal sealed record ResidualCandidate(string Path, string Category, bool IsUserData, long SizeBytes, bool HasReparsePoint)
{
    public string SizeLabel => SizeBytes < 1024 * 1024
        ? $"{SizeBytes / 1024d:0} Ko"
        : $"{SizeBytes / (1024d * 1024d):0.0} Mo";
}

internal static class ResidualCleanup
{
    public static async Task<List<ResidualCandidate>> FindAsync(InstalledApp app, IReadOnlyList<InstalledApp> remainingApps)
    {
        return await Task.Run(() => Find(app, remainingApps));
    }

    private static List<ResidualCandidate> Find(InstalledApp app, IReadOnlyList<InstalledApp> remainingApps)
    {
        var candidates = new Dictionary<string, (string Category, bool IsUserData)>(StringComparer.OrdinalIgnoreCase);
        var nameTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddNameToken(app.Name);
        AddNameToken(app.PackageName);
        if (!string.IsNullOrWhiteSpace(app.InstallLocation))
        {
            try { AddNameToken(Path.GetFileName(Path.TrimEndingDirectorySeparator(app.InstallLocation.Trim().Trim('"')))); }
            catch { }
        }

        void AddNameToken(string? value)
        {
            var token = Normalize(value ?? "");
            if (token.Length >= 3) nameTokens.Add(token);
        }

        void AddDirectory(string path, string category, bool userData)
        {
            try
            {
                path = Path.GetFullPath(path);
                if (!Directory.Exists(path) || IsProtectedRoot(path)) return;
                var nameToken = Normalize(Path.GetFileName(path));
                if (!nameTokens.Contains(nameToken)) return;
                if (IsUsedByOtherApp(path, app, remainingApps)) return;
                candidates[path] = (category, userData);
            }
            catch { }
        }

        if (!string.IsNullOrWhiteSpace(app.InstallLocation))
        {
            var install = app.InstallLocation.Trim().Trim('"');
            if (Directory.Exists(install)) AddDirectory(install, "Dossier d’installation", userData: false);
        }

        var applicationRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) is { Length: > 0 } local ? Path.Combine(local, "..", "LocalLow") : ""
        }.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        foreach (var root in applicationRoots)
        {
            var userData = IsWithinUserData(root);
            var category = userData ? "Données et préférences utilisateur" : "Fichiers du programme";
            FindMatchingDirectories(root, depth: 0, maxDepth: 3, nameTokens, category, userData, AddDirectory);
        }

        return candidates.Select(pair =>
        {
            var (size, reparse) = Measure(pair.Key);
            return new ResidualCandidate(pair.Key, pair.Value.Category, pair.Value.IsUserData, size, reparse);
        }).OrderBy(c => c.IsUserData).ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsWithinUserData(string path)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var normalized = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return new[] { local, roaming, Path.Combine(Path.GetDirectoryName(local) ?? local, "LocalLow") }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Any(root => normalized.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    private static void FindMatchingDirectories(string parent, int depth, int maxDepth, HashSet<string> nameTokens,
        string category, bool userData, Action<string, string, bool> addDirectory)
    {
        try
        {
            foreach (var child in Directory.EnumerateDirectories(parent, "*", SearchOption.TopDirectoryOnly))
            {
                var info = new DirectoryInfo(child);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                var token = Normalize(info.Name);
                if (nameTokens.Contains(token))
                {
                    addDirectory(child, category, userData);
                    // This is the app's own directory. Do not separately offer nested pieces of it.
                    continue;
                }
                if (depth < maxDepth) FindMatchingDirectories(child, depth + 1, maxDepth, nameTokens, category, userData, addDirectory);
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        catch (SecurityException) { }
    }

    private static bool IsUsedByOtherApp(string candidate, InstalledApp current, IReadOnlyList<InstalledApp> remaining)
    {
        foreach (var app in remaining)
        {
            if (app.Id.Equals(current.Id, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.IsNullOrWhiteSpace(app.InstallLocation)) continue;
            try
            {
                var other = Path.GetFullPath(app.InstallLocation.Trim().Trim('"')).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var folder = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (other.StartsWith(folder, StringComparison.OrdinalIgnoreCase) || folder.StartsWith(other, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
        }
        return false;
    }

    private static bool IsProtectedRoot(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        var protectedRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
        }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Path.GetFullPath(x).TrimEnd(Path.DirectorySeparatorChar));
        return protectedRoots.Any(root => full.Equals(root, StringComparison.OrdinalIgnoreCase));
    }

    private static (long Size, bool HasReparsePoint) Measure(string path)
    {
        long bytes = 0;
        var hasReparse = false;
        var pending = new Stack<string>();
        pending.Push(path);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            try
            {
                var info = new DirectoryInfo(current);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) { hasReparse = true; continue; }
                foreach (var file in info.EnumerateFiles())
                {
                    if ((file.Attributes & FileAttributes.ReparsePoint) != 0) { hasReparse = true; continue; }
                    bytes += file.Length;
                }
                foreach (var child in info.EnumerateDirectories())
                {
                    if ((child.Attributes & FileAttributes.ReparsePoint) != 0) { hasReparse = true; continue; }
                    pending.Push(child.FullName);
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            catch (SecurityException) { }
        }
        return (bytes, hasReparse);
    }

    public static async Task DeleteSelectedAsync(IEnumerable<ResidualCandidate> selected)
    {
        foreach (var candidate in selected)
        {
            if (candidate.HasReparsePoint) throw new InvalidOperationException("Un dossier contient un lien vers un autre emplacement ; il n’a pas été supprimé.");
            if (Directory.Exists(candidate.Path))
            {
                if (IsProtectedRoot(candidate.Path)) throw new InvalidOperationException("Le chemin vise un dossier Windows protégé.");
                if (HasReparsePoint(candidate.Path)) throw new InvalidOperationException("Un lien vers un autre emplacement a été détecté dans le dossier ; il n’a pas été supprimé.");
                await Task.Run(() => Directory.Delete(candidate.Path, recursive: true));
            }
        }
    }

    private static bool HasReparsePoint(string path)
    {
        var pending = new Stack<string>();
        pending.Push(path);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            try
            {
                var info = new DirectoryInfo(current);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) return true;
                foreach (var child in info.EnumerateDirectories())
                {
                    if ((child.Attributes & FileAttributes.ReparsePoint) != 0) return true;
                    pending.Push(child.FullName);
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
        return false;
    }

    private static string Normalize(string value) => new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}

internal sealed class ResidualReviewForm : Form
{
    private readonly CheckedListBox list = new();
    private readonly List<ResidualCandidate> candidates;

    public IReadOnlyList<ResidualCandidate> SelectedCandidates => list.CheckedItems.Cast<ResidualCandidate>().ToArray();

    public ResidualReviewForm(string appName, List<ResidualCandidate> found)
    {
        candidates = found;
        Text = "Restes après désinstallation";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(690, 500);
        BackColor = Color.FromArgb(15, 17, 22);
        ForeColor = Color.FromArgb(241, 243, 247);
        Font = new Font("Segoe UI", 9.5f);

        var title = new Label { Text = $"Restes détectés pour {appName}", Font = new Font("Segoe UI Semibold", 17f), ForeColor = ForeColor, AutoSize = true, Location = new Point(24, 22) };
        var subtitle = new Label
        {
            Text = "Choisis les dossiers propres à cette application. Les données utilisateur sont décochées par défaut.",
            ForeColor = Color.FromArgb(166, 172, 184), AutoSize = false, Location = new Point(26, 61), Size = new Size(640, 42)
        };
        list.Location = new Point(24, 112);
        list.Size = new Size(642, 300);
        list.BackColor = Color.FromArgb(23, 26, 33);
        list.ForeColor = ForeColor;
        list.BorderStyle = BorderStyle.FixedSingle;
        list.Font = new Font("Segoe UI", 9f);
        list.CheckOnClick = true;
        list.FormattingEnabled = true;
        list.IntegralHeight = false;
        foreach (var candidate in candidates)
        {
            var index = list.Items.Add(candidate);
            list.SetItemChecked(index, !candidate.IsUserData && !candidate.HasReparsePoint);
        }
        list.Format += (_, e) =>
        {
            if (e.ListItem is ResidualCandidate c)
                e.Value = $"{(c.HasReparsePoint ? "IGNORÉ" : c.IsUserData ? "DONNÉES" : "FICHIERS")}  ·  {c.SizeLabel}  ·  {c.Path}";
        };

        var note = new Label
        {
            Text = "Les entrées du registre, composants partagés, pilotes et fichiers personnels ne sont pas supprimés.",
            ForeColor = Color.FromArgb(166, 172, 184), AutoSize = false, Location = new Point(26, 420), Size = new Size(640, 32)
        };
        var cancel = MakeButton("Garder les restes", false);
        cancel.Location = new Point(396, 458);
        cancel.DialogResult = DialogResult.Cancel;
        var delete = MakeButton("Supprimer la sélection", true);
        delete.Location = new Point(526, 458);
        delete.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };

        Controls.AddRange([title, subtitle, list, note, cancel, delete]);
        CancelButton = cancel;
        AcceptButton = delete;
    }

    private static Button MakeButton(string text, bool primary) => new()
    {
        Text = text,
        Size = new Size(primary ? 140 : 120, 34),
        FlatStyle = FlatStyle.Flat,
        BackColor = primary ? Color.FromArgb(226, 58, 79) : Color.FromArgb(39, 43, 53),
        ForeColor = Color.White,
        Font = new Font("Segoe UI Semibold", 9f),
        Cursor = Cursors.Hand
    };
}

