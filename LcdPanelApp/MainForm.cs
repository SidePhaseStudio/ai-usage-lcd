using System.Diagnostics;

namespace LcdPanelApp;

public sealed class MainForm : Form
{
    private readonly AppSettings settings;
    private readonly MonitorService monitor;
    private readonly PanelWorker panel;
    private readonly PictureBox preview = new() { Name = "LcdPreview", Size = new(480, 480), Location = new(24, 66), SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Label codexStatus, claudeStatus, kimiStatus, lcdStatus;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    private readonly NotifyIcon tray;
    private readonly Icon appIcon = AppAppearance.LoadIcon(32);
    private readonly Icon trayIcon = AppAppearance.LoadIcon(32);
    private bool iconsDisposed;
    private bool closing, stopped, boundsScaled, exitRequested;
    public MainForm(AppSettings settings, Action? saveSettings = null, bool startServices = true)
    {
        this.settings = settings;
        AutoScaleMode = AutoScaleMode.None;
        monitor = new(settings); panel = new(settings, monitor);
        Text = "AI Usage LCD 3.5 · CraigyBabyJ";
        ClientSize = new(1030, 600); MinimumSize = new(1046, 639);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = DashboardRenderer.Background; ForeColor = Color.White;
        Font = new Font("Segoe UI", 10);
        Icon = appIcon;
        Controls.Add(preview);
        AddLabel("AI Usage LCD 3.5", 24, 18, 440, 30, 18, true);
        AddLabel("Layout", 24, 557, 70, 25, 10);
        var orientationSelector = new ComboBox { Name = "OrientationSelector", Location = new(94, 553), Size = new(165, 28), DropDownStyle = ComboBoxStyle.DropDownList };
        orientationSelector.Items.AddRange(["Landscape", "Portrait"]);
        orientationSelector.SelectedItem = settings.Orientation;
        Controls.Add(orientationSelector);
        var previewHint = AddLabel("", 274, 557, 230, 25, 9);
        void UpdateHint() => previewHint.Text = settings.Orientation == "Landscape" ? "480 × 320 · turn LCD clockwise" : "320 × 480 · upright LCD";
        UpdateHint();
        bool restoringOrientation = false;
        orientationSelector.SelectedIndexChanged += (_, _) =>
        {
            if (restoringOrientation || orientationSelector.SelectedItem is not string selected) return;
            string oldOrientation = settings.Orientation;
            try
            {
                settings.Orientation = selected;
                if (saveSettings != null) saveSettings(); else settings.Save();
            }
            catch (Exception ex)
            {
                settings.Orientation = oldOrientation;
                restoringOrientation = true; orientationSelector.SelectedItem = oldOrientation; restoringOrientation = false;
                if (!startServices) throw;
                MessageBox.Show(this, ex.Message, "Layout not saved", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            UpdateHint(); RefreshView(); panel.RequestRepaint();
        };
        AddLabel("YOUR SUBSCRIPTIONS", 376, 64, 460, 25, 11, true);
        codexStatus = AddLabel("Codex · connecting...", 376, 92, 465, 62, 10);
        claudeStatus = AddLabel("Claude · connecting...", 376, 158, 465, 62, 10);
        kimiStatus = AddLabel("Kimi · connecting...", 376, 224, 465, 62, 10);
        lcdStatus = AddLabel("Looking for LCD...", 376, 292, 460, 30, 10);
        AddLabel("OpenAI admin key", 376, 329, 114, 24, 10);
        var openAiAdminKey = new TextBox { Name = "OpenAiAdminKey", Location = new(490, 326), Width = 240, UseSystemPasswordChar = true, PlaceholderText = string.IsNullOrWhiteSpace(settings.OpenAiAdminKeyProtected) ? "Optional · enables API today" : "Saved · paste to replace" };
        Controls.Add(openAiAdminKey);
        var brightnessLabel = AddLabel("Brightness N/A", 376, 356, 114, 24, 10);
        var brightness = new NumericUpDown { Location = new(490, 354), Width = 70, Minimum = 0, Maximum = 100, Value = settings.BrightnessPercent };
        Controls.Add(brightness);
        brightness.Enabled = false;
        brightness.AccessibleDescription = "Brightness is available only on identified Rev A panels, not legacy XFZX panels.";
        timer.Tick += (_, _) => { brightness.Enabled = panel.SupportsBrightness; brightnessLabel.Text = panel.SupportsBrightness ? "Brightness" : "Brightness N/A"; };
        AddLabel("Refresh (sec)", 587, 356, 120, 24, 10);
        var refresh = new NumericUpDown { Location = new(715, 354), Width = 95, Minimum = 60, Maximum = 3600, Increment = 30, Value = settings.RefreshSeconds };
        Controls.Add(refresh);
        AddLabel(settings.ClaudeSource == "StatusLine" ? "Claude: terminal status-line feed (not desktop activity)" : "Claude: subscription usage · pauses automatically if rate limited", 376, 576, 455, 23, 9);
        AddLabel("LCD port", 376, 399, 100, 24, 10);
        var port = new TextBox { Location = new(490, 396), Width = 100, PlaceholderText = "Auto", Text = settings.ComPort };
        Controls.Add(port);
        AddButton("Clear API key", 740, 326, 70, () =>
        {
            string oldOpenAiAdminKey = settings.OpenAiAdminKeyProtected;
            try
            {
                settings.OpenAiAdminKeyProtected = ""; settings.Save(); OpenAiApiCosts.ForgetCache();
                openAiAdminKey.Clear(); openAiAdminKey.PlaceholderText = "Optional · enables API today"; monitor.RequestRefresh();
            }
            catch (Exception ex)
            {
                settings.OpenAiAdminKeyProtected = oldOpenAiAdminKey;
                MessageBox.Show(this, ex.Message, "API key not cleared", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        });
        AddButton("Save settings", 609, 393, 201, () =>
        {
            string oldPort = settings.ComPort, oldOpenAiAdminKey = settings.OpenAiAdminKeyProtected;
            int oldBrightness = settings.BrightnessPercent, oldRefresh = settings.RefreshSeconds;
            try
            {
                settings.ComPort = port.Text; settings.BrightnessPercent = (int)brightness.Value; settings.RefreshSeconds = (int)refresh.Value;
                if (!string.IsNullOrWhiteSpace(openAiAdminKey.Text)) settings.SetOpenAiAdminKey(openAiAdminKey.Text);
                settings.Save(); OpenAiApiCosts.ForgetCache(); openAiAdminKey.Clear(); openAiAdminKey.PlaceholderText = string.IsNullOrWhiteSpace(settings.OpenAiAdminKeyProtected) ? "Optional · enables API today" : "Saved · paste to replace";
                if (oldPort != settings.ComPort) panel.Reconnect(); monitor.RequestRefresh();
            }
            catch (Exception ex)
            {
                settings.ComPort = oldPort; settings.BrightnessPercent = oldBrightness; settings.RefreshSeconds = oldRefresh; settings.OpenAiAdminKeyProtected = oldOpenAiAdminKey;
                MessageBox.Show(this, ex.Message, "Settings not saved", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        });
        AddButton("Refresh now", 376, 442, 135, () => monitor.RequestRefresh());
        AddButton("Reconnect LCD", 522, 442, 144, () => panel.Reconnect());
        AddButton("Hide to tray", 677, 442, 133, Hide);
        AddButton("Set up / repair Codex", 376, 489, 210, RepairCodexSignIn);
        AddButton("Set up / repair Claude", 600, 489, 210, RepairClaudeSignIn);
        string? startupMigrationError = null;
        try { if (startServices) StartupRegistration.MigrateLegacyIfEnabled(); }
        catch (Exception ex) { startupMigrationError = ex.Message; }
        bool changingStartup = false;
        var startup = new CheckBox { Text = "Start in tray when I sign in to Windows", Location = new(376, 541), Size = new(430, 28), Checked = StartupRegistration.IsEnabled() };
        startup.CheckedChanged += (_, _) =>
        {
            if (changingStartup) return;
            try
            {
                if (startup.Checked) StartupRegistration.Enable();
                else StartupRegistration.Disable();
            }
            catch (Exception ex)
            {
                changingStartup = true; startup.Checked = StartupRegistration.IsEnabled(); changingStartup = false;
                MessageBox.Show(this, ex.Message, "Windows startup setting", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        Controls.Add(startup);
        tray = new NotifyIcon { Icon = trayIcon, Text = "AI Usage LCD 3.5", Visible = startServices };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open dashboard", null, (_, _) => ShowDashboard());
        menu.Items.Add("Refresh usage", null, (_, _) => monitor.RequestRefresh());
        menu.Items.Add("Set up / repair Codex", null, (_, _) => RepairCodexSignIn());
        menu.Items.Add("Set up / repair Claude", null, (_, _) => RepairClaudeSignIn());
        menu.Items.Add("Exit", null, (_, _) => { exitRequested = true; Close(); });
        AppAppearance.ThemeMenu(menu);
        tray.ContextMenuStrip = menu; tray.DoubleClick += (_, _) => ShowDashboard();
        timer.Tick += (_, _) => RefreshView();
        Shown += (_, _) =>
        {
            if (startServices) { monitor.Start(); panel.Start(); timer.Start(); }
            RefreshView();
            if (Environment.GetCommandLineArgs().Contains("--tray")) Hide();
            if (startupMigrationError != null) MessageBox.Show(this, startupMigrationError, "Windows startup setting", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };
        FormClosing += OnClosing;
        // Reserve a full 480px preview area for either orientation.
        foreach (Control control in Controls) if (control.Left >= 376) control.Left += 160;
        AppAppearance.ThemeInputs(this);
        // Programmatically created controls have no designer autoscale baseline.
        // Fonts already use points at the monitor DPI; scale their pixel bounds once.
        Load += (_, _) =>
        {
            if (boundsScaled) return;
            boundsScaled = true;
            float scale = DeviceDpi / 96f;
            if (Math.Abs(scale - 1) < 0.01) return;
            foreach (Control control in Controls)
                control.Bounds = new Rectangle((int)(control.Left * scale), (int)(control.Top * scale), (int)(control.Width * scale), (int)(control.Height * scale));
            ClientSize = new Size((int)(1030 * scale), (int)(600 * scale));
            MinimumSize = Size;
            CenterToScreen();
        };
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        AppAppearance.ApplyTitleBar(Handle);
    }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg is 0x031A or 0x0320 or 0x001A && IsHandleCreated) AppAppearance.ApplyTitleBar(Handle);
    }
    internal Icon TrayIcon => tray.Icon!;
    internal void RenderWindowPreview(string path)
    {
        CreateControl(); OnLoad(EventArgs.Empty); RefreshView();
        using var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(BackColor);
        // Render controls individually because the test form never becomes visible.
        foreach (Control control in Controls) control.DrawToBitmap(bitmap, control.Bounds);
        bitmap.Save(path);
    }
    private void ShowDashboard() { Show(); WindowState = FormWindowState.Normal; Activate(); }
    private void OpenLink(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { MessageBox.Show(this, "Could not open the usage page in your browser."); } }
    private void RepairCodexSignIn()
    {
        string? executable = CodexReader.FindExecutable(settings.CodexExecutable);
        if (executable == null)
        {
            MessageBox.Show(this, "Codex CLI was not found. Install or update Codex, then try again.", "Codex sign-in", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            Process.Start(CodexReader.CreateInteractiveLoginProcess(executable));
            MessageBox.Show(this, "Complete the official ChatGPT sign-in in the terminal and browser. The dashboard will pick it up automatically; Refresh now checks immediately.", "Codex sign-in", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not start Codex sign-in. {ex.Message}", "Codex sign-in", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
    private void RepairClaudeSignIn()
    {
        string? executable = ClaudeCredentialRefresher.FindClaudeExecutable();
        if (executable == null)
        {
            MessageBox.Show(this, "Claude Code was not found. Install or update Claude Code, then try again.", "Claude sign-in", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            Process.Start(ClaudeCredentialRefresher.CreateInteractiveLoginProcess(executable));
            MessageBox.Show(this, "Complete the official Claude sign-in in the terminal and browser. The dashboard will pick it up automatically; Refresh now checks immediately.", "Claude sign-in", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not start Claude sign-in. {ex.Message}", "Claude sign-in", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
    private Label AddLabel(string text, int x, int y, int width, int height, int fontSize, bool bold = false)
    {
        var label = new Label { Text = text, Location = new(x, y), Size = new(width, height), Font = new Font("Segoe UI", fontSize, bold ? FontStyle.Bold : FontStyle.Regular), ForeColor = bold ? Color.White : DashboardRenderer.Muted };
        Controls.Add(label); return label;
    }
    private Button AddButton(string text, int x, int y, int width, Action action)
    {
        var button = new Button { Text = text, Location = new(x, y), Size = new(width, 34), BackColor = DashboardRenderer.Card, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        button.FlatAppearance.BorderColor = Color.FromArgb(66, 82, 100);
        button.Click += (_, _) => action(); Controls.Add(button); return button;
    }
    private void RefreshView()
    {
        var data = monitor.Snapshot;
        var old = preview.Image;
        preview.Image = DashboardRenderer.Render(data.Codex, data.Claude, data.Kimi, DateTimeOffset.Now, settings.RefreshSeconds, settings.Orientation);
        old?.Dispose();
        codexStatus.Text = Describe(data.Codex); claudeStatus.Text = Describe(data.Claude); kimiStatus.Text = Describe(data.Kimi);
        lcdStatus.Text = panel.Status;
    }
    private string Describe(UsageSnapshot snapshot)
    {
        string windows = string.Join("  |  ", snapshot.Windows.Select(w => $"{w.Label}: {w.UsedPercent:0.#}% used"));
        string state = snapshot.IsStale(DateTimeOffset.Now, settings.RefreshSeconds) && snapshot.UpdatedAt != null ? "STALE · " : "";
        return $"{snapshot.Provider} · {snapshot.Plan.ToUpperInvariant()}\n{state}{snapshot.Status}\n{windows}\n" + (snapshot.UpdatedAt.HasValue ? $"Last successful read: {snapshot.UpdatedAt.Value.ToLocalTime():ddd HH:mm:ss}" : "No usage reading yet. Unknown is not 0%.") + (snapshot.Credits is { } credits ? $"\nTop-up credits remaining: {credits}" : "");
    }
    private async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (ShouldHideOnClose(e.CloseReason, exitRequested))
        {
            e.Cancel = true;
            Hide();
            return;
        }
        if (stopped) return;
        e.Cancel = true;
        if (closing) return;
        closing = true; Enabled = false; Text = "AI Usage LCD · stopping..."; timer.Stop();
        await Task.WhenAll(monitor.StopAsync(), panel.StopAsync());
        tray.Visible = false; tray.ContextMenuStrip?.Dispose(); tray.Dispose(); timer.Dispose();
        preview.Image?.Dispose(); panel.Dispose(); monitor.Dispose(); stopped = true; Close();
    }
    internal static bool ShouldHideOnClose(CloseReason reason, bool exitRequested) =>
        !exitRequested && reason == CloseReason.UserClosing;
    protected override void Dispose(bool disposing)
    {
        // Also clean up an unshown form used for local render/interaction tests.
        if (disposing && !stopped)
        {
            timer.Dispose(); tray.ContextMenuStrip?.Dispose(); tray.Dispose();
            preview.Image?.Dispose(); panel.Dispose(); monitor.Dispose(); stopped = true;
        }
        base.Dispose(disposing);
        if (disposing && !iconsDisposed) { appIcon.Dispose(); trayIcon.Dispose(); iconsDisposed = true; }
    }
}
