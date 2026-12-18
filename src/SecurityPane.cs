namespace UnistallApp;

internal sealed class SecurityPane : UserControl
{
    private readonly Label engineValue = new();
    private readonly Label protectionValue = new();
    private readonly Label signaturesValue = new();
    private readonly TextBox targetBox = UiTheme.MakeTextBox("Sélectionne un fichier ou un dossier à analyser");
    private readonly CheckBox scanOnlyBox = new();
    private readonly TextBox logBox = new();
    private readonly Button refreshButton = UiTheme.MakeButton("Actualiser l’état", false, 140);
    private readonly Button updateButton = UiTheme.MakeButton("Mettre à jour les signatures", false, 190);
    private readonly Button quickButton = UiTheme.MakeButton("Analyse rapide", false, 130);
    private readonly Button fullButton = UiTheme.MakeButton("Analyse complète du PC", false, 180);
    private readonly Button customButton = UiTheme.MakeButton("Analyser la cible", true, 150);
    private readonly Button cancelButton = UiTheme.MakeButton("Arrêter l’analyse", false, 140);
    private readonly Label status = UiTheme.MakeStatus();
    private readonly ProgressBar progress = new();
    private CancellationTokenSource? cancellation;
    private bool busy;

    internal SecurityPane()
    {
        Dock = DockStyle.Fill;
        BackColor = UiTheme.Canvas;
        Padding = new Padding(24, 0, 24, 18);
        BuildInterface();
        Load += async (_, _) => await RefreshStatusAsync();
    }

    internal void SetTarget(string path)
    {
        targetBox.Text = path;
        status.Text = "Cible reçue depuis l’explorateur. Lance l’analyse quand tu es prêt.";
    }

    private void BuildInterface()
    {
        var title = new Label
        {
            Dock = DockStyle.Top,
            Height = 72,
            Text = "Sécurité — Microsoft Defender\r\nAnalyse les fichiers et dossiers avec l’antivirus Windows. Aucun moteur de détection n’est infaillible.",
            Font = new Font("Segoe UI Semibold", 14f),
            ForeColor = UiTheme.TextMain,
            BackColor = UiTheme.Canvas,
            Padding = new Padding(0, 6, 0, 0)
        };

        var cards = new TableLayoutPanel { Dock = DockStyle.Top, Height = 76, ColumnCount = 3, BackColor = UiTheme.Canvas };
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        cards.Controls.Add(CreateStatusCard("MOTEUR ANTIVIRUS", engineValue), 0, 0);
        cards.Controls.Add(CreateStatusCard("PROTECTION EN TEMPS RÉEL", protectionValue), 1, 0);
        cards.Controls.Add(CreateStatusCard("SIGNATURES", signaturesValue), 2, 0);

        var targetPanel = new TableLayoutPanel { Dock = DockStyle.Top, Height = 52, ColumnCount = 5, BackColor = UiTheme.Canvas, Padding = new Padding(0, 8, 0, 8) };
        targetPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        targetPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        targetPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115));
        targetPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 156));
        targetPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240));
        targetBox.Dock = DockStyle.Fill;
        targetBox.Margin = new Padding(0, 0, 8, 0);
        var fileButton = UiTheme.MakeButton("Fichier…", false, 94);
        var folderButton = UiTheme.MakeButton("Dossier…", false, 109);
        fileButton.Dock = DockStyle.Fill;
        folderButton.Dock = DockStyle.Fill;
        fileButton.Click += (_, _) => BrowseFile();
        folderButton.Click += (_, _) => BrowseFolder();
        customButton.Dock = DockStyle.Fill;
        customButton.Click += async (_, _) => await StartOperationAsync(DefenderScanKind.Custom);
        scanOnlyBox.Text = "Cible : analyse seule, sans quarantaine automatique";
        scanOnlyBox.Checked = true;
        scanOnlyBox.Dock = DockStyle.Fill;
        scanOnlyBox.ForeColor = UiTheme.TextMuted;
        scanOnlyBox.BackColor = UiTheme.Canvas;
        scanOnlyBox.AutoEllipsis = true;
        targetPanel.Controls.Add(targetBox, 0, 0);
        targetPanel.Controls.Add(fileButton, 1, 0);
        targetPanel.Controls.Add(folderButton, 2, 0);
        targetPanel.Controls.Add(customButton, 3, 0);
        targetPanel.Controls.Add(scanOnlyBox, 4, 0);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 52, BackColor = UiTheme.Canvas, WrapContents = false, Padding = new Padding(0, 8, 0, 8) };
        quickButton.Click += async (_, _) => await StartOperationAsync(DefenderScanKind.Quick);
        fullButton.Click += async (_, _) => await StartOperationAsync(DefenderScanKind.Full);
        refreshButton.Click += async (_, _) => await RefreshStatusAsync();
        updateButton.Click += async (_, _) => await StartOperationAsync(DefenderScanKind.SignatureUpdate);
        cancelButton.Click += (_, _) => cancellation?.Cancel();
        cancelButton.Enabled = false;
        progress.Style = ProgressBarStyle.Marquee;
        progress.Size = new Size(120, 12);
        progress.Margin = new Padding(4, 12, 0, 0);
        progress.Visible = false;
        actions.Controls.AddRange([quickButton, fullButton, refreshButton, updateButton, cancelButton, progress]);

        logBox.Dock = DockStyle.Fill;
        logBox.Multiline = true;
        logBox.ReadOnly = true;
        logBox.ScrollBars = ScrollBars.Both;
        logBox.WordWrap = false;
        logBox.BackColor = Color.FromArgb(8, 10, 13);
        logBox.ForeColor = Color.FromArgb(188, 222, 201);
        logBox.BorderStyle = BorderStyle.FixedSingle;
        logBox.Font = new Font("Consolas", 9f);
        logBox.Text = "Le journal de Microsoft Defender apparaîtra ici.\r\nUne analyse ciblée peut être lancée sur n’importe quel chemin accessible.\r\n";
        status.Text = "Interrogation de Microsoft Defender…";

        Controls.Add(logBox);
        Controls.Add(status);
        Controls.Add(actions);
        Controls.Add(targetPanel);
        Controls.Add(cards);
        Controls.Add(title);
    }

    private static Control CreateStatusCard(string caption, Label value)
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Surface, Margin = new Padding(0, 0, 10, 0) };
        var label = new Label { Text = caption, AutoSize = true, Font = new Font("Segoe UI Semibold", 8.5f), ForeColor = UiTheme.TextMuted, Location = new Point(14, 10) };
        value.AutoSize = false;
        value.Size = new Size(300, 32);
        value.Location = new Point(14, 33);
        value.Font = new Font("Segoe UI Semibold", 10f);
        value.ForeColor = UiTheme.TextMain;
        value.AutoEllipsis = true;
        panel.Controls.AddRange([label, value]);
        return panel;
    }

    private async Task RefreshStatusAsync()
    {
        if (busy) return;
        refreshButton.Enabled = false;
        try
        {
            var result = await DefenderService.GetStatusAsync();
            engineValue.Text = result.EngineAvailable ? "Microsoft Defender détecté" : "Defender introuvable";
            engineValue.ForeColor = result.EngineAvailable ? UiTheme.Success : UiTheme.Danger;
            protectionValue.Text = result.RealTimeProtection switch { true => "Active", false => "Désactivée ou prise en charge ailleurs", null => "État inconnu" };
            protectionValue.ForeColor = result.RealTimeProtection == true ? UiTheme.Success : UiTheme.Warning;
            signaturesValue.Text = string.IsNullOrWhiteSpace(result.SignatureVersion) ? "Version inconnue" : result.SignatureVersion;
            signaturesValue.Text += string.IsNullOrWhiteSpace(result.SignatureUpdated) ? "" : " · " + result.SignatureUpdated;
            status.Text = result.Message;
        }
        catch (Exception ex) { status.Text = "Impossible de lire l’état de Defender : " + ex.Message; }
        finally { refreshButton.Enabled = !busy; }
    }

    private async Task StartOperationAsync(DefenderScanKind kind)
    {
        if (busy) return;
        var path = targetBox.Text.Trim().Trim('"');
        if (kind == DefenderScanKind.Custom && string.IsNullOrWhiteSpace(path))
        {
            MessageBox.Show(this, "Choisis d’abord un fichier ou un dossier.", "Cible manquante", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (kind == DefenderScanKind.Full)
        {
            var answer = MessageBox.Show(this, "Une analyse complète peut durer longtemps et ralentir le PC. Tu pourras l’arrêter depuis cette fenêtre. Continuer ?",
                "Analyse complète", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
        }
        if (kind is DefenderScanKind.Quick or DefenderScanKind.Full)
        {
            var answer = MessageBox.Show(this, "Les analyses rapides et complètes suivent la configuration de Microsoft Defender et peuvent mettre des menaces en quarantaine. Le mode « analyse seule » est réservé à une cible précise. Continuer ?",
                "Action automatique de Defender", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
        }
        else if (kind == DefenderScanKind.Custom && !scanOnlyBox.Checked)
        {
            var answer = MessageBox.Show(this, "Tu as désactivé le mode « analyse seule ». Microsoft Defender pourra mettre des menaces en quarantaine selon sa configuration. Continuer ?",
                "Action automatique de Defender", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
        }

        SetBusy(true);
        cancellation = new CancellationTokenSource();
        logBox.Clear();
        AppendLog(kind switch
        {
            DefenderScanKind.Quick => "Démarrage de l’analyse rapide…",
            DefenderScanKind.Full => "Démarrage de l’analyse complète…",
            DefenderScanKind.Custom => "Démarrage de l’analyse ciblée : " + path,
            _ => "Démarrage de la mise à jour des signatures…"
        });
        try
        {
            var exitCode = await DefenderService.RunAsync(kind, path, scanOnlyBox.Checked, AppendLog, cancellation.Token);
            status.Text = exitCode == 2 && kind != DefenderScanKind.SignatureUpdate
                ? "Defender signale une menace non traitée, une action requise ou une erreur d’analyse. Consulte le journal et la Sécurité Windows."
                : $"Defender a terminé (code {exitCode}). Consulte le journal pour le détail.";
            AppendLog($"Opération terminée avec le code {exitCode}.");
        }
        catch (OperationCanceledException)
        {
            status.Text = "Opération arrêtée à ta demande.";
            AppendLog("Opération arrêtée par l’utilisateur.");
        }
        catch (Exception ex)
        {
            status.Text = "L’opération Defender a échoué : " + ex.Message;
            AppendLog("ERREUR : " + ex.Message);
        }
        finally
        {
            cancellation.Dispose();
            cancellation = null;
            SetBusy(false);
            await RefreshStatusAsync();
        }
    }

    private void BrowseFile()
    {
        using var dialog = new OpenFileDialog { Title = "Choisir un fichier à analyser", CheckFileExists = true, Multiselect = false };
        if (dialog.ShowDialog(this) == DialogResult.OK) targetBox.Text = dialog.FileName;
    }

    private void BrowseFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Choisir un dossier à analyser", ShowNewFolderButton = false, UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) targetBox.Text = dialog.SelectedPath;
    }

    private void AppendLog(string line)
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action<string>(AppendLog), line); } catch { }
            return;
        }
        logBox.AppendText(line + Environment.NewLine);
    }

    private void SetBusy(bool value)
    {
        busy = value;
        quickButton.Enabled = !value;
        fullButton.Enabled = !value;
        customButton.Enabled = !value;
        updateButton.Enabled = !value;
        refreshButton.Enabled = !value;
        cancelButton.Enabled = value;
        targetBox.Enabled = !value;
        scanOnlyBox.Enabled = !value;
        progress.Visible = value;
        Cursor = value ? Cursors.WaitCursor : Cursors.Default;
    }
}
