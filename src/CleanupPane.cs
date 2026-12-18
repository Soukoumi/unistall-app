namespace UnistallApp;

internal sealed class CleanupPane : UserControl
{
    private readonly DataGridView grid = new();
    private readonly Button scanButton = UiTheme.MakeButton("Mesurer les caches", true, 160);
    private readonly Button cleanButton = UiTheme.MakeButton("Nettoyer la sélection", false, 180);
    private readonly Button cancelButton = UiTheme.MakeButton("Arrêter", false, 90);
    private readonly ProgressBar progress = new();
    private readonly Label status = UiTheme.MakeStatus();
    private CancellationTokenSource? cancellation;
    private bool busy;
    private bool hasScan;

    internal CleanupPane()
    {
        Dock = DockStyle.Fill;
        BackColor = UiTheme.Canvas;
        Padding = new Padding(24, 0, 24, 18);
        BuildInterface();
    }

    private void BuildInterface()
    {
        var title = new Label
        {
            Dock = DockStyle.Top,
            Height = 72,
            Text = "Nettoyage du cache\r\nUniquement des emplacements connus : jamais tes documents, mots de passe, cookies ou dossiers Windows arbitraires.",
            Font = new Font("Segoe UI Semibold", 14f),
            ForeColor = UiTheme.TextMain,
            BackColor = UiTheme.Canvas,
            Padding = new Padding(0, 6, 0, 0)
        };

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 52,
            BackColor = UiTheme.Canvas,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 8)
        };
        scanButton.Click += async (_, _) => await ScanAsync();
        cleanButton.Click += async (_, _) => await CleanAsync();
        cancelButton.Click += (_, _) => cancellation?.Cancel();
        cleanButton.Enabled = false;
        cancelButton.Enabled = false;
        progress.Style = ProgressBarStyle.Marquee;
        progress.Size = new Size(150, 12);
        progress.Margin = new Padding(8, 12, 0, 0);
        progress.Visible = false;
        toolbar.Controls.AddRange([scanButton, cleanButton, cancelButton, progress]);

        var explanation = new Label
        {
            Dock = DockStyle.Top,
            Height = 46,
            Text = "Les caches cochés par défaut sont recréables. Ferme les navigateurs et applications concernés pour éviter les fichiers verrouillés. La suppression est définitive et demande toujours confirmation.",
            ForeColor = UiTheme.TextMuted,
            BackColor = UiTheme.Canvas,
            AutoEllipsis = true
        };

        ConfigureGrid();
        grid.Dock = DockStyle.Fill;
        status.Text = "Lance une mesure avant de nettoyer. Aucune analyse ne supprime de fichier.";
        Controls.Add(grid);
        Controls.Add(status);
        Controls.Add(explanation);
        Controls.Add(toolbar);
        Controls.Add(title);
        PopulateTargets();
    }

    private void ConfigureGrid()
    {
        UiTheme.StyleGrid(grid);
        grid.ReadOnly = false;
        grid.EditMode = DataGridViewEditMode.EditOnEnter;
        grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "selected", HeaderText = "", FillWeight = 5, ReadOnly = false });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "name", HeaderText = "CACHE", FillWeight = 28, ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "size", HeaderText = "TAILLE", FillWeight = 12, ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "files", HeaderText = "FICHIERS", FillWeight = 11, ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "description", HeaderText = "CONTENU ET PRÉCAUTIONS", FillWeight = 58, ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "path", HeaderText = "EMPLACEMENT", FillWeight = 42, ReadOnly = true });
        grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
    }

    private void PopulateTargets()
    {
        grid.Rows.Clear();
        foreach (var target in CacheCatalog.GetTargets())
        {
            var row = grid.Rows[grid.Rows.Add(target.SelectedByDefault, target.Name, "—", "—", target.Description, target.Path)];
            row.Tag = target;
            row.Cells[0].ReadOnly = false;
            row.Cells[0].ToolTipText = target.Path;
        }
    }

    private async Task ScanAsync()
    {
        if (busy) return;
        hasScan = false;
        SetBusy(true, "Mesure des caches en cours…");
        cancellation = new CancellationTokenSource();
        try
        {
            var targets = grid.Rows.Cast<DataGridViewRow>().Select(row => (CacheTarget)row.Tag!).ToList();
            var results = await CacheCleaner.ScanAsync(targets, cancellation.Token);
            foreach (var row in grid.Rows.Cast<DataGridViewRow>())
            {
                if (row.Tag is not CacheTarget target) continue;
                var result = results.FirstOrDefault(item => item.Target.Id == target.Id);
                if (result is null) continue;
                row.Cells["size"].Value = UiTheme.FormatBytes(result.SizeBytes);
                row.Cells["files"].Value = result.FileCount.ToString("N0") + (result.ErrorCount > 0 ? $" ({result.ErrorCount} illisible(s))" : "");
            }
            var total = results.Sum(item => item.SizeBytes);
            status.Text = $"Mesure terminée : {UiTheme.FormatBytes(total)} dans {results.Sum(item => item.FileCount):N0} fichier(s). Rien n’a été supprimé.";
            hasScan = true;
        }
        catch (OperationCanceledException) { status.Text = "Mesure arrêtée. Aucun fichier n’a été supprimé."; }
        catch (Exception ex) { status.Text = "La mesure a échoué : " + ex.Message; }
        finally
        {
            cancellation.Dispose();
            cancellation = null;
            SetBusy(false, status.Text);
        }
    }

    private async Task CleanAsync()
    {
        if (busy) return;
        var selected = grid.Rows.Cast<DataGridViewRow>()
            .Where(row => row.Cells[0].Value is true && row.Tag is CacheTarget)
            .Select(row => (CacheTarget)row.Tag!).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(this, "Coche au moins un cache à nettoyer.", "Aucune sélection", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var names = string.Join("\n", selected.Select(target => "• " + target.Name));
        var answer = MessageBox.Show(this,
            $"Supprimer définitivement le contenu éligible de ces {selected.Count} cache(s) ?\n\n{names}\n\nLes fichiers utilisés, protégés ou liés à un autre emplacement seront conservés. Cette action ne passe pas par la Corbeille.",
            "Confirmer le nettoyage", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;

        SetBusy(true, "Nettoyage en cours…");
        cancellation = new CancellationTokenSource();
        CacheCleanupResult? result = null;
        try
        {
            result = await CacheCleaner.CleanAsync(selected.Select(target => target.Id), cancellation.Token);
            status.Text = $"Nettoyage terminé : {UiTheme.FormatBytes(result.FreedBytes)} libérés, {result.DeletedFiles:N0} fichier(s) supprimé(s), {result.SkippedFiles:N0} conservé(s).";
        }
        catch (OperationCanceledException) { status.Text = "Nettoyage arrêté. Les fichiers déjà supprimés ne peuvent pas être restaurés."; }
        catch (Exception ex) { status.Text = "Le nettoyage a été interrompu : " + ex.Message; }
        finally
        {
            cancellation.Dispose();
            cancellation = null;
            SetBusy(false, status.Text);
        }

        if (result is not null)
        {
            var details = result.Errors.Count == 0 ? "Aucune erreur signalée." : string.Join("\n", result.Errors.Take(8));
            MessageBox.Show(this,
                $"{UiTheme.FormatBytes(result.FreedBytes)} libérés.\n{result.DeletedFiles:N0} fichier(s) supprimé(s).\n{result.SkippedFiles:N0} élément(s) conservé(s).\n\n{details}",
                "Rapport de nettoyage", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        await ScanAsync();
    }

    private void SetBusy(bool value, string message)
    {
        busy = value;
        status.Text = message;
        scanButton.Enabled = !value;
        cleanButton.Enabled = !value && hasScan;
        cancelButton.Enabled = value;
        grid.Enabled = !value;
        progress.Visible = value;
        Cursor = value ? Cursors.WaitCursor : Cursors.Default;
    }
}
