using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace UnistallApp;

public partial class Form1 : Form
{
    private readonly List<InstalledApp> allApps = [];
    private readonly DataGridView appGrid = new();
    private readonly TextBox searchBox = new();
    private readonly ComboBox filterBox = new();
    private readonly Button scanButton = new();
    private readonly Button updateButton = new();
    private readonly Button uninstallButton = new();
    private readonly Label statusLabel = new();
    private readonly Label countLabel = new();
    private readonly Label detailName = new();
    private readonly Label detailMeta = new();
    private readonly Label detailPath = new();
    private readonly Label totalValue = new();
    private readonly Label readyValue = new();
    private readonly Label protectedValue = new();
    private readonly ProgressBar scanProgress = new();
    private CancellationTokenSource? updateCancellation;
    private bool isBusy;
    private bool isUpdating;
    private bool restartStarted;

    private static readonly Color Canvas = Color.FromArgb(11, 13, 17);
    private static readonly Color Surface = Color.FromArgb(20, 23, 30);
    private static readonly Color SurfaceRaised = Color.FromArgb(27, 31, 40);
    private static readonly Color Border = Color.FromArgb(43, 48, 60);
    private static readonly Color Primary = Color.FromArgb(228, 62, 82);
    private static readonly Color TextMain = Color.FromArgb(243, 244, 247);
    private static readonly Color TextMuted = Color.FromArgb(153, 160, 174);

    public Form1()
    {
        Text = "Unistall — Applications, nettoyage et sécurité";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1100, 700);
        ClientSize = new Size(1380, 860);
        BackColor = Canvas;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        BuildInterface();
        FormClosing += (_, _) => updateCancellation?.Cancel();
    }

    private void BuildInterface()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 88, BackColor = Canvas, Padding = new Padding(26, 17, 26, 12) };
        var badge = new Label
        {
            Text = "U", TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI Semibold", 19f),
            ForeColor = Color.White, BackColor = Primary, Size = new Size(46, 46), Location = new Point(26, 19)
        };
        badge.Region = new Region(new Rectangle(0, 0, badge.Width, badge.Height));
        var title = new Label { Text = "Unistall", AutoSize = true, Font = new Font("Segoe UI Semibold", 20f), ForeColor = TextMain, Location = new Point(84, 15) };
        var subtitle = new Label { Text = "Centre de maintenance et de sécurité Windows · v" + UpdateService.CurrentVersionLabel, AutoSize = true, Font = new Font("Segoe UI", 9.5f), ForeColor = TextMuted, Location = new Point(86, 49) };
        scanButton.Text = "Scanner les applications";
        scanButton.Size = new Size(205, 42);
        scanButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        scanButton.Location = new Point(ClientSize.Width - 230, 23);
        StyleButton(scanButton, primary: true);
        scanButton.Click += async (_, _) => await ScanAsync();
        updateButton.Text = "Vérifier la MAJ";
        updateButton.Size = new Size(158, 42);
        updateButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        updateButton.Location = new Point(ClientSize.Width - 400, 23);
        StyleButton(updateButton, primary: false);
        updateButton.Click += async (_, _) => await CheckForUpdatesAsync();
        header.Resize += (_, _) =>
        {
            scanButton.Location = new Point(header.ClientSize.Width - scanButton.Width - 26, 22);
            updateButton.Location = new Point(scanButton.Left - updateButton.Width - 12, 22);
        };
        header.Controls.AddRange([badge, title, subtitle, scanButton, updateButton]);

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Canvas, Padding = new Padding(24, 10, 24, 18) };
        var cards = new TableLayoutPanel { Dock = DockStyle.Top, Height = 83, ColumnCount = 3, RowCount = 1, BackColor = Canvas, Margin = Padding.Empty };
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        cards.Controls.Add(CreateStatCard("APPLICATIONS DÉTECTÉES", totalValue), 0, 0);
        cards.Controls.Add(CreateStatCard("DÉSINSTALLABLES", readyValue), 1, 0);
        cards.Controls.Add(CreateStatCard("PROTÉGÉES", protectedValue), 2, 0);

        var filterRow = new Panel { Dock = DockStyle.Top, Height = 60, Padding = new Padding(0, 14, 0, 8), BackColor = Canvas };
        searchBox.PlaceholderText = "Rechercher une application…";
        searchBox.Location = new Point(0, 12);
        searchBox.Size = new Size(360, 34);
        StyleTextBox(searchBox);
        searchBox.TextChanged += (_, _) => RenderApps();
        filterBox.DropDownStyle = ComboBoxStyle.DropDownList;
        filterBox.Items.AddRange(["Toutes les applications", "Désinstallables", "Protégées"]);
        filterBox.SelectedIndex = 0;
        filterBox.Location = new Point(374, 12);
        filterBox.Size = new Size(210, 34);
        filterBox.BackColor = SurfaceRaised;
        filterBox.ForeColor = TextMain;
        filterBox.FlatStyle = FlatStyle.Flat;
        filterBox.SelectedIndexChanged += (_, _) => RenderApps();
        countLabel.AutoSize = true;
        countLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        countLabel.TextAlign = ContentAlignment.MiddleRight;
        countLabel.ForeColor = TextMuted;
        countLabel.Location = new Point(700, 19);
        filterRow.Resize += (_, _) => countLabel.Location = new Point(filterRow.ClientSize.Width - countLabel.Width, 20);
        filterRow.Controls.AddRange([searchBox, filterBox, countLabel]);

        ConfigureGrid();
        appGrid.Dock = DockStyle.Fill;
        appGrid.SelectionChanged += (_, _) => UpdateDetails();

        var detail = new Panel { Dock = DockStyle.Bottom, Height = 154, BackColor = Surface, Padding = new Padding(18, 15, 18, 14) };
        detailName.Text = "Sélectionne une application";
        detailName.AutoSize = true;
        detailName.Font = new Font("Segoe UI Semibold", 13f);
        detailName.ForeColor = TextMain;
        detailName.Location = new Point(18, 13);
        detailMeta.AutoSize = true;
        detailMeta.ForeColor = TextMuted;
        detailMeta.Location = new Point(20, 44);
        detailPath.AutoSize = false;
        detailPath.ForeColor = TextMuted;
        detailPath.Location = new Point(20, 70);
        detailPath.Size = new Size(680, 38);
        uninstallButton.Text = "Désinstaller cette application";
        uninstallButton.Size = new Size(242, 42);
        uninstallButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        uninstallButton.Location = new Point(detail.ClientSize.Width - 260, 28);
        uninstallButton.Enabled = false;
        StyleButton(uninstallButton, primary: true);
        uninstallButton.Click += async (_, _) => await UninstallSelectedAsync();
        detail.Resize += (_, _) =>
        {
            uninstallButton.Location = new Point(detail.ClientSize.Width - uninstallButton.Width - 18, 28);
            detailPath.Width = Math.Max(240, detail.ClientSize.Width - uninstallButton.Width - 62);
        };
        detail.Controls.AddRange([detailName, detailMeta, detailPath, uninstallButton]);

        var statusBar = new Panel { Dock = DockStyle.Bottom, Height = 28, BackColor = Canvas };
        statusLabel.Text = "Prêt à scanner. Le scan ne supprime aucun fichier.";
        statusLabel.AutoSize = true;
        statusLabel.ForeColor = TextMuted;
        statusLabel.Location = new Point(4, 6);
        scanProgress.Visible = false;
        scanProgress.Style = ProgressBarStyle.Marquee;
        scanProgress.Size = new Size(150, 12);
        scanProgress.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        scanProgress.Location = new Point(0, 7);
        statusBar.Controls.AddRange([statusLabel, scanProgress]);
        statusBar.Resize += (_, _) => scanProgress.Location = new Point(statusBar.ClientSize.Width - scanProgress.Width - 4, 7);

        body.Controls.Add(appGrid);
        body.Controls.Add(detail);
        body.Controls.Add(statusBar);
        body.Controls.Add(filterRow);
        body.Controls.Add(cards);

        var tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            DrawMode = TabDrawMode.OwnerDrawFixed,
            ItemSize = new Size(190, 44),
            SizeMode = TabSizeMode.Fixed,
            Font = new Font("Segoe UI Semibold", 9.5f),
            BackColor = Canvas,
            Padding = new Point(18, 8)
        };
        tabs.DrawItem += UiTheme.DrawTab;
        var appsPage = new TabPage("  Applications  ") { BackColor = Canvas };
        appsPage.Controls.Add(body);
        var explorerPage = new TabPage("  Explorateur  ") { BackColor = Canvas };
        var explorer = new ExplorerPane { Dock = DockStyle.Fill };
        explorerPage.Controls.Add(explorer);
        var cleanupPage = new TabPage("  Nettoyage  ") { BackColor = Canvas };
        cleanupPage.Controls.Add(new CleanupPane { Dock = DockStyle.Fill });
        var securityPage = new TabPage("  Sécurité  ") { BackColor = Canvas };
        var security = new SecurityPane { Dock = DockStyle.Fill };
        securityPage.Controls.Add(security);
        explorer.ScanRequested += path =>
        {
            security.SetTarget(path);
            tabs.SelectedTab = securityPage;
        };
        tabs.TabPages.AddRange([appsPage, explorerPage, cleanupPage, securityPage]);
        tabs.SelectedIndexChanged += (_, _) => scanButton.Visible = tabs.SelectedTab == appsPage;
        Controls.Add(tabs);
        Controls.Add(header);
        UpdateStats();
        UpdateDetails();
    }

    private Control CreateStatCard(string caption, Label value)
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Surface, Margin = new Padding(0, 0, 10, 0), Padding = new Padding(14, 12, 12, 10) };
        var label = new Label { Text = caption, AutoSize = true, Font = new Font("Segoe UI Semibold", 8.5f), ForeColor = TextMuted, Location = new Point(14, 10) };
        value.AutoSize = true;
        value.Text = "—";
        value.Font = new Font("Segoe UI Semibold", 18f);
        value.ForeColor = TextMain;
        value.Location = new Point(14, 32);
        panel.Controls.AddRange([label, value]);
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(Border);
            e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        };
        return panel;
    }

    private void ConfigureGrid()
    {
        appGrid.BackgroundColor = Surface;
        appGrid.BorderStyle = BorderStyle.None;
        appGrid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        appGrid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        appGrid.EnableHeadersVisualStyles = false;
        appGrid.ColumnHeadersDefaultCellStyle.BackColor = SurfaceRaised;
        appGrid.ColumnHeadersDefaultCellStyle.ForeColor = TextMuted;
        appGrid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9f);
        appGrid.ColumnHeadersHeight = 38;
        appGrid.DefaultCellStyle.BackColor = Surface;
        appGrid.DefaultCellStyle.ForeColor = TextMain;
        appGrid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(50, 39, 49);
        appGrid.DefaultCellStyle.SelectionForeColor = Color.White;
        appGrid.DefaultCellStyle.Font = new Font("Segoe UI", 9.5f);
        appGrid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(23, 26, 33);
        appGrid.RowTemplate.Height = 36;
        appGrid.RowHeadersVisible = false;
        appGrid.AllowUserToAddRows = false;
        appGrid.AllowUserToDeleteRows = false;
        appGrid.AllowUserToResizeRows = false;
        appGrid.MultiSelect = false;
        appGrid.ReadOnly = true;
        appGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        appGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        appGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "name", HeaderText = "APPLICATION", FillWeight = 28 });
        appGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "publisher", HeaderText = "ÉDITEUR", FillWeight = 20 });
        appGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "version", HeaderText = "VERSION", FillWeight = 12 });
        appGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "kind", HeaderText = "TYPE", FillWeight = 11 });
        appGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "status", HeaderText = "ÉTAT", FillWeight = 17 });
        appGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "advice", HeaderText = "RECOMMANDATION", FillWeight = 34 });
        appGrid.CellFormatting += (_, e) =>
        {
            var statusColumn = appGrid.Columns["status"];
            if (statusColumn is not null && e.ColumnIndex == statusColumn.Index && e.Value is string text && e.CellStyle is not null)
                e.CellStyle.ForeColor = text == "Prête" ? Color.FromArgb(100, 220, 160) : Color.FromArgb(247, 185, 100);
        };
    }

    private static void StyleButton(Button button, bool primary)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = primary ? Primary : SurfaceRaised;
        button.ForeColor = Color.White;
        button.Font = new Font("Segoe UI Semibold", 9.5f);
        button.Cursor = Cursors.Hand;
        button.UseVisualStyleBackColor = false;
    }

    private void StyleTextBox(TextBox box)
    {
        box.BackColor = SurfaceRaised;
        box.ForeColor = TextMain;
        box.BorderStyle = BorderStyle.FixedSingle;
        box.Font = new Font("Segoe UI", 9.5f);
    }

    private async Task ScanAsync()
    {
        if (isBusy) return;
        SetBusy(true, "Scan des entrées d’installation de Windows…");
        try
        {
            var scan = await ApplicationScanner.ScanAsync();
            allApps.Clear();
            allApps.AddRange(scan.Apps);
            RenderApps();
            UpdateStats();
            statusLabel.Text = scan.Note ?? $"Scan terminé : {allApps.Count:N0} applications trouvées. Aucune suppression n’a été effectuée.";
        }
        catch (Exception ex)
        {
            statusLabel.Text = "Le scan a échoué.";
            MessageBox.Show(this, "Impossible de lire la liste des applications installées.\n\n" + ex.Message,
                "Échec du scan", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { SetBusy(false, statusLabel.Text); }
    }

    private void RenderApps()
    {
        var query = searchBox.Text.Trim();
        var mode = filterBox.SelectedIndex;
        appGrid.Rows.Clear();
        foreach (var app in allApps)
        {
            if (mode == 1 && !app.CanUninstall) continue;
            if (mode == 2 && !app.IsProtected) continue;
            if (query.Length > 0 && !Contains(app.Name, query) && !Contains(app.Publisher, query) && !Contains(app.Version, query)) continue;
            var row = appGrid.Rows[appGrid.Rows.Add(app.Name, string.IsNullOrWhiteSpace(app.Publisher) ? "—" : app.Publisher,
                string.IsNullOrWhiteSpace(app.Version) ? "—" : app.Version,
                app.Kind == AppKind.Store ? "Microsoft Store" : "Bureau",
                app.Status, app.Advice)];
            row.Tag = app;
        }
        countLabel.Text = $"{appGrid.Rows.Count:N0} affichée(s)";
        UpdateDetails();
    }

    private void UpdateStats()
    {
        totalValue.Text = allApps.Count.ToString("N0");
        readyValue.Text = allApps.Count(a => a.CanUninstall).ToString("N0");
        protectedValue.Text = allApps.Count(a => a.IsProtected).ToString("N0");
        countLabel.Text = $"{appGrid.Rows.Count:N0} affichée(s)";
    }

    private void UpdateDetails()
    {
        var app = SelectedApp();
        if (app is null)
        {
            detailName.Text = "Sélectionne une application";
            detailMeta.Text = "";
            detailPath.Text = "";
            uninstallButton.Enabled = false;
            uninstallButton.Text = "Désinstaller cette application";
            return;
        }
        detailName.Text = app.Name;
        detailMeta.Text = string.Join("   ·   ", new[]
        {
            string.IsNullOrWhiteSpace(app.Publisher) ? "Éditeur inconnu" : app.Publisher,
            string.IsNullOrWhiteSpace(app.Version) ? "Version inconnue" : "Version " + app.Version,
            app.Kind == AppKind.Store ? "Microsoft Store" : "Application de bureau"
        });
        var technicalDetail = app.IsProtected ? app.ProtectionReason
            : app.CanUninstall ? (string.IsNullOrWhiteSpace(app.InstallLocation) ? "Le chemin d’installation n’est pas indiqué par Windows." : app.InstallLocation)
            : "Windows ne fournit pas de désinstalleur que l’app peut lancer en sécurité.";
        detailPath.Text = app.Advice + "\n" + technicalDetail;
        uninstallButton.Enabled = app.CanUninstall && !isBusy;
        uninstallButton.Text = app.CanUninstall ? "Désinstaller cette application" : "Désinstallation indisponible";
    }

    private InstalledApp? SelectedApp() => appGrid.CurrentRow?.Tag as InstalledApp;
    private static bool Contains(string source, string query) => source.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    private async Task UninstallSelectedAsync()
    {
        var app = SelectedApp();
        if (app is null || !app.CanUninstall || isBusy) return;
        var answer = MessageBox.Show(this,
            $"Unistall va ouvrir le désinstalleur enregistré par Windows pour :\n\n{app.Name}\n{(string.IsNullOrWhiteSpace(app.Publisher) ? "" : app.Publisher + "\n")}{(string.IsNullOrWhiteSpace(app.Version) ? "" : "Version " + app.Version + "\n")}\nLa suppression ne commencera qu’après ta confirmation ici. Windows peut ensuite afficher sa propre demande. Continuer ?",
            "Confirmer la désinstallation", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;

        SetBusy(true, $"Désinstallation de {app.Name}…");
        try
        {
            if (app.Kind == AppKind.Store)
            {
                await ApplicationScanner.UninstallStoreAppAsync(app);
            }
            else
            {
                if (!UninstallCommandParser.TryParse(app.UninstallCommand, app.InstallLocation, out var fileName, out var arguments))
                    throw new InvalidOperationException("Le désinstalleur n’est plus disponible. Aucun fichier n’a été supprimé.");
                var startInfo = new ProcessStartInfo { FileName = fileName, Arguments = arguments, UseShellExecute = true };
                if (!string.IsNullOrWhiteSpace(app.InstallLocation) && Directory.Exists(app.InstallLocation)) startInfo.WorkingDirectory = app.InstallLocation;
                using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Windows n’a pas pu lancer le désinstalleur.");
                await process.WaitForExitAsync();
            }

            statusLabel.Text = "Vérification des fichiers restants…";
            var updated = await ApplicationScanner.ScanAsync();
            var stillPresent = updated.Apps.Any(a => a.Id.Equals(app.Id, StringComparison.OrdinalIgnoreCase));
            if (stillPresent)
            {
                await ApplyScanAsync(updated);
                MessageBox.Show(this,
                    "L’entrée de l’application est toujours présente. Unistall n’a pas touché à ses dossiers restants, pour éviter de supprimer des fichiers tant que l’état est incertain.",
                    "Vérification terminée", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            await ApplyScanAsync(updated);
            var leftovers = await ResidualCleanup.FindAsync(app, updated.Apps);
            leftovers = leftovers.Where(x => !x.HasReparsePoint).ToList();
            if (leftovers.Count == 0)
            {
                statusLabel.Text = "Désinstallation terminée. Aucun dossier résiduel connu n’a été trouvé.";
                MessageBox.Show(this, "Désinstallation terminée. Aucun dossier résiduel connu n’a été trouvé.",
                    "Terminé", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var review = new ResidualReviewForm(app.Name, leftovers);
            if (review.ShowDialog(this) == DialogResult.OK)
            {
                var selected = review.SelectedCandidates;
                if (selected.Count > 0)
                {
                    var paths = string.Join("\n", selected.Select(x => "• " + x.Path));
                    var cleanAnswer = MessageBox.Show(this,
                        $"Supprimer ces {selected.Count} dossier(s) ?\n\n{paths}\n\nCette action ne passe pas par la Corbeille.",
                        "Confirmer le nettoyage", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                    if (cleanAnswer == DialogResult.Yes)
                    {
                        await ResidualCleanup.DeleteSelectedAsync(selected);
                        statusLabel.Text = $"Désinstallation terminée. {selected.Count} dossier(s) résiduel(s) supprimé(s).";
                    }
                    else statusLabel.Text = "Désinstallation terminée. Les restes sélectionnés ont été conservés.";
                }
                else statusLabel.Text = "Désinstallation terminée. Aucun reste n’a été supprimé.";
            }
            else statusLabel.Text = "Désinstallation terminée. Les fichiers restants ont été conservés.";
        }
        catch (Exception ex)
        {
            statusLabel.Text = "La désinstallation ou le nettoyage a rencontré une erreur.";
            MessageBox.Show(this, "Unistall n’a pas pu terminer l’opération.\n\n" + ex.Message,
                "Opération interrompue", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false, statusLabel.Text);
            await ScanAsync();
        }
    }

    private async Task CheckForUpdatesAsync()
    {
        if (isUpdating) return;
        SetUpdateBusy(true);
        updateCancellation = new CancellationTokenSource();
        try
        {
            updateButton.Text = "Recherche…";
            var update = await UpdateService.GetLatestAsync(updateCancellation.Token);
            if (update is null || !update.IsNewerThanCurrent())
            {
                MessageBox.Show(this,
                    update is null
                        ? "Aucune release GitHub compatible avec la mise à jour automatique n’a été trouvée."
                        : $"Tu utilises déjà la dernière version (v{UpdateService.CurrentVersionLabel}).",
                    "Mise à jour Unistall", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var notes = update.Notes.Trim();
            if (notes.Length > 1200) notes = notes[..1200] + "…";
            if (string.IsNullOrWhiteSpace(notes)) notes = "Aucune note de version fournie.";
            var size = update.SizeBytes > 0 ? UiTheme.FormatBytes(update.SizeBytes) : "taille inconnue";
            var answer = MessageBox.Show(this,
                $"La version {update.Tag} est disponible (version actuelle : v{UpdateService.CurrentVersionLabel}).\nTaille : {size}.\n\n{notes}\n\n" +
                "L’application va télécharger cette release depuis GitHub, se fermer, remplacer l’exécutable puis redémarrer. Une copie de l’ancienne version sera restaurée si l’installation échoue. Continuer ?",
                "Installer la mise à jour", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
            if (answer != DialogResult.Yes) return;

            var progress = new Progress<int>(percent => updateButton.Text = percent < 100 ? $"MAJ {percent} %" : "Préparation…");
            var downloaded = await UpdateService.DownloadAsync(update, progress, updateCancellation.Token);
            UpdateInstaller.LaunchAndRestart(downloaded);
            restartStarted = true;
            Application.Exit();
        }
        catch (OperationCanceledException)
        {
            statusLabel.Text = "Vérification ou téléchargement de la mise à jour annulé.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "La mise à jour n’a pas pu être effectuée. Aucun changement n’a été installé.\n\n" + ex.Message,
                "Échec de la mise à jour", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            updateCancellation?.Dispose();
            updateCancellation = null;
            if (!restartStarted) SetUpdateBusy(false);
        }
    }

    private void SetUpdateBusy(bool value)
    {
        isUpdating = value;
        updateButton.Enabled = !value && !isBusy;
        scanButton.Enabled = !value && !isBusy;
        updateButton.Text = value ? updateButton.Text : "Vérifier la MAJ";
        Cursor = value ? Cursors.WaitCursor : Cursors.Default;
    }

    private async Task ApplyScanAsync(ScanResult scan)
    {
        allApps.Clear();
        allApps.AddRange(scan.Apps);
        RenderApps();
        UpdateStats();
        if (scan.Note is not null) statusLabel.Text = scan.Note;
        await Task.CompletedTask;
    }

    private void SetBusy(bool busy, string message)
    {
        isBusy = busy;
        statusLabel.Text = message;
        scanProgress.Visible = busy;
        scanButton.Enabled = !busy && !isUpdating;
        updateButton.Enabled = !busy && !isUpdating;
        searchBox.Enabled = !busy;
        filterBox.Enabled = !busy;
        UpdateDetails();
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
    }
}
