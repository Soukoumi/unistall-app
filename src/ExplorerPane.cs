using System.Diagnostics;
using System.Security;

namespace UnistallApp;

internal sealed record ExplorerEntry(string Name, string Path, bool IsDirectory, long SizeBytes, DateTime LastWriteTime, PathAssessment Assessment);
internal sealed record ExplorerReadResult(IReadOnlyList<ExplorerEntry> Entries, int SkippedCount, string? Error);

internal sealed class ExplorerPane : UserControl
{
    private readonly ComboBox driveBox = new();
    private readonly TextBox pathBox = UiTheme.MakeTextBox("Ex. C:\\ ou D:\\Jeux");
    private readonly DataGridView grid = new();
    private readonly Label status = UiTheme.MakeStatus();
    private readonly Button upButton = UiTheme.MakeButton("Dossier parent", false, 120);
    private readonly Button refreshButton = UiTheme.MakeButton("Actualiser", false, 100);
    private readonly Button openButton = UiTheme.MakeButton("Voir dans Windows", false, 140);
    private readonly Button scanButton = UiTheme.MakeButton("Analyser avec Defender", true, 180);
    private string currentPath = "";
    private bool busy;
    private int navigationVersion;

    internal event Action<string>? ScanRequested;

    internal ExplorerPane()
    {
        Dock = DockStyle.Fill;
        BackColor = UiTheme.Canvas;
        Padding = new Padding(24, 0, 24, 18);
        BuildInterface();
        Load += (_, _) => LoadDrives();
    }

    private void BuildInterface()
    {
        var title = new Label
        {
            Dock = DockStyle.Top,
            Height = 72,
            Text = "Explorateur de fichiers\r\nParcours les lecteurs accessibles. Aucun fichier ne peut être supprimé depuis cet écran.",
            Font = new Font("Segoe UI Semibold", 14f),
            ForeColor = UiTheme.TextMain,
            BackColor = UiTheme.Canvas,
            Padding = new Padding(0, 6, 0, 0)
        };

        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 52,
            BackColor = UiTheme.Canvas,
            ColumnCount = 6,
            Padding = new Padding(0, 8, 0, 8)
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 146));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 186));

        driveBox.Dock = DockStyle.Fill;
        driveBox.DropDownStyle = ComboBoxStyle.DropDownList;
        driveBox.BackColor = UiTheme.SurfaceRaised;
        driveBox.ForeColor = UiTheme.TextMain;
        driveBox.FlatStyle = FlatStyle.Flat;
        driveBox.Margin = new Padding(0, 0, 8, 0);
        driveBox.SelectedIndexChanged += (_, _) =>
        {
            if (driveBox.SelectedItem is DriveInfo drive && !busy) _ = NavigateAsync(drive.RootDirectory.FullName);
        };
        pathBox.Dock = DockStyle.Fill;
        pathBox.Margin = new Padding(0, 0, 8, 0);
        pathBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            _ = NavigateAsync(pathBox.Text);
        };
        foreach (var button in new[] { upButton, refreshButton, openButton, scanButton })
        {
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(0, 0, 6, 0);
        }
        upButton.Click += async (_, _) => await GoToParent();
        refreshButton.Click += async (_, _) => await NavigateAsync(currentPath);
        openButton.Click += (_, _) => OpenInWindows();
        scanButton.Click += (_, _) =>
        {
            var path = SelectedEntry()?.Path ?? currentPath;
            if (!string.IsNullOrWhiteSpace(path)) ScanRequested?.Invoke(path);
        };

        toolbar.Controls.Add(driveBox, 0, 0);
        toolbar.Controls.Add(pathBox, 1, 0);
        toolbar.Controls.Add(upButton, 2, 0);
        toolbar.Controls.Add(refreshButton, 3, 0);
        toolbar.Controls.Add(openButton, 4, 0);
        toolbar.Controls.Add(scanButton, 5, 0);

        ConfigureGrid();
        grid.Dock = DockStyle.Fill;
        status.Text = "Choisis un lecteur ou saisis un chemin. La classification est indicative, pas une autorisation de suppression.";

        Controls.Add(grid);
        Controls.Add(status);
        Controls.Add(toolbar);
        Controls.Add(title);
    }

    private void ConfigureGrid()
    {
        UiTheme.StyleGrid(grid);
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "name", HeaderText = "NOM", FillWeight = 27 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "type", HeaderText = "TYPE", FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "size", HeaderText = "TAILLE", FillWeight = 10 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "modified", HeaderText = "MODIFIÉ LE", FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "importance", HeaderText = "IMPORTANCE", FillWeight = 16 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "advice", HeaderText = "RECOMMANDATION", FillWeight = 48 });
        grid.CellDoubleClick += async (_, e) =>
        {
            if (e.RowIndex < 0 || grid.Rows[e.RowIndex].Tag is not ExplorerEntry entry || !entry.IsDirectory || busy) return;
            await NavigateAsync(entry.Path);
        };
        grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || grid.Columns[e.ColumnIndex].Name != "importance" || grid.Rows[e.RowIndex].Tag is not ExplorerEntry entry) return;
            e.CellStyle.ForeColor = entry.Assessment.Color;
            e.CellStyle.SelectionForeColor = entry.Assessment.Color;
        };
        grid.SelectionChanged += (_, _) =>
        {
            var entry = SelectedEntry();
            if (entry is null) return;
            status.Text = entry.Path + "  —  " + entry.Assessment.Explanation;
        };
    }

    private void LoadDrives()
    {
        driveBox.Items.Clear();
        driveBox.Format += (_, e) =>
        {
            if (e.ListItem is DriveInfo info)
                e.Value = info.Name + (string.IsNullOrWhiteSpace(info.VolumeLabel) ? "" : " — " + info.VolumeLabel);
        };
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady)) driveBox.Items.Add(drive);
        }
        catch (Exception ex) { status.Text = "Lecteurs indisponibles : " + ex.Message; }
        var initial = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(initial)) initial = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        _ = NavigateAsync(initial);
    }

    private async Task NavigateAsync(string path)
    {
        if (busy) return;
        if (string.IsNullOrWhiteSpace(path)) return;
        var version = ++navigationVersion;
        SetBusy(true);
        status.Text = "Lecture du dossier…";
        try
        {
            var result = await Task.Run(() => ReadDirectory(path));
            if (version != navigationVersion) return;
            if (result.Error is not null && result.Entries.Count == 0)
            {
                status.Text = result.Error;
                MessageBox.Show(this, result.Error, "Dossier inaccessible", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            currentPath = Path.GetFullPath(path);
            pathBox.Text = currentPath;
            Render(result);
        }
        catch (Exception ex)
        {
            status.Text = "Lecture impossible : " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private static ExplorerReadResult ReadDirectory(string path)
    {
        if (!Directory.Exists(path)) return new([], 0, "Le dossier n’existe pas ou n’est plus accessible.");
        var entries = new List<ExplorerEntry>();
        var skipped = 0;
        string? globalError = null;
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(path))
            {
                try
                {
                    var info = new DirectoryInfo(directory);
                    entries.Add(new(info.Name, info.FullName, true, 0, info.LastWriteTime, PathAdvisor.Assess(info.FullName, true)));
                }
                catch (Exception ex) when (IsAccessError(ex)) { skipped++; }
            }
            foreach (var file in Directory.EnumerateFiles(path))
            {
                try
                {
                    var info = new FileInfo(file);
                    entries.Add(new(info.Name, info.FullName, false, info.Length, info.LastWriteTime, PathAdvisor.Assess(info.FullName, false)));
                }
                catch (Exception ex) when (IsAccessError(ex)) { skipped++; }
            }
        }
        catch (Exception ex) when (IsAccessError(ex)) { globalError = "Accès refusé ou dossier illisible : " + ex.Message; }
        return new(entries.OrderByDescending(e => e.IsDirectory).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), skipped, globalError);
    }

    private void Render(ExplorerReadResult result)
    {
        grid.Rows.Clear();
        foreach (var entry in result.Entries)
        {
            var row = grid.Rows[grid.Rows.Add(entry.Name, entry.IsDirectory ? "Dossier" : Path.GetExtension(entry.Name) is { Length: > 0 } ext ? ext.ToUpperInvariant() + " — Fichier" : "Fichier",
                entry.IsDirectory ? "—" : UiTheme.FormatBytes(entry.SizeBytes), entry.LastWriteTime.ToString("dd/MM/yyyy HH:mm"),
                entry.Assessment.Label, entry.Assessment.Explanation)];
            row.Tag = entry;
            row.Cells[0].ToolTipText = entry.Path;
        }
        status.Text = $"{result.Entries.Count:N0} élément(s) affiché(s)" + (result.SkippedCount > 0 ? $" · {result.SkippedCount} illisible(s)" : "") +
            (result.Error is null ? "" : " · " + result.Error);
    }

    private ExplorerEntry? SelectedEntry() => grid.CurrentRow?.Tag as ExplorerEntry;

    private async Task GoToParent()
    {
        if (busy || string.IsNullOrWhiteSpace(currentPath)) return;
        try
        {
            var parent = Directory.GetParent(currentPath);
            if (parent is not null) await NavigateAsync(parent.FullName);
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private void OpenInWindows()
    {
        var path = SelectedEntry()?.Path ?? currentPath;
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var arguments = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"";
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = arguments, UseShellExecute = true });
        }
        catch (Exception ex) { status.Text = "Ouverture impossible : " + ex.Message; }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        driveBox.Enabled = !value;
        pathBox.Enabled = !value;
        upButton.Enabled = !value;
        refreshButton.Enabled = !value;
        openButton.Enabled = !value;
        scanButton.Enabled = !value;
        Cursor = value ? Cursors.WaitCursor : Cursors.Default;
    }

    private static bool IsAccessError(Exception ex) => ex is UnauthorizedAccessException or IOException or SecurityException or NotSupportedException;
}
