using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LcdPanelApp;

public sealed class AppSettings
{
    public int BrightnessPercent { get; set; } = 65;
    public string ComPort { get; set; } = "";
    public int RefreshSeconds { get; set; } = 120;
    public string Orientation { get; set; } = "Landscape";
    public string CodexExecutable { get; set; } = "";
    public string ClaudeStatusLinePath { get; set; } = "";
    public string ClaudeSource { get; set; } = "Subscription";
    public string KimiApiKey { get; set; } = "";
    public string OpenAiAdminKeyProtected { get; set; } = "";
    public static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CraigyBabyJ", "AiUsageLcd");
    public static string SettingsPath => Path.Combine(DataDirectory, "settings.json");
    public static AppSettings Load()
    {
        Directory.CreateDirectory(DataDirectory);
        string file = File.Exists(SettingsPath) ? SettingsPath : Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        AppSettings settings = File.Exists(file) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file)) ?? new() : new();
        settings.Normalize();
        return settings;
    }
    public void Normalize()
    {
        BrightnessPercent = Math.Clamp(BrightnessPercent, 0, 100);
        RefreshSeconds = Math.Clamp(RefreshSeconds, 60, 3600);
        Orientation = string.Equals(Orientation, "Portrait", StringComparison.OrdinalIgnoreCase) ? "Portrait" : "Landscape";
        ComPort ??= ""; CodexExecutable ??= ""; ClaudeStatusLinePath ??= ""; KimiApiKey ??= ""; OpenAiAdminKeyProtected ??= "";
        ClaudeSource = string.Equals(ClaudeSource, "StatusLine", StringComparison.OrdinalIgnoreCase) ? "StatusLine" : "Subscription";
        ComPort = ComPort.Trim().ToUpperInvariant();
        if (ComPort.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(ComPort, @"^COM\d+$")) throw new InvalidDataException("COM port must be blank (automatic) or COM followed by a number.");
    }
    public void Save() => SaveTo(SettingsPath);
    public string? GetOpenAiAdminKey()
    {
        if (string.IsNullOrWhiteSpace(OpenAiAdminKeyProtected)) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(OpenAiAdminKeyProtected), null, DataProtectionScope.CurrentUser)); }
        catch (CryptographicException) { return null; }
        catch (FormatException) { return null; }
    }
    public void SetOpenAiAdminKey(string key) => OpenAiAdminKeyProtected = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));
    internal void SaveTo(string path)
    {
        Normalize();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, true);
    }
}

public sealed class MonitorService : IDisposable
{
    private readonly AppSettings settings;
    private readonly object gate = new();
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim refreshLock = new(1, 1);
    private readonly SemaphoreSlim wake = new(0, 1);
    private readonly IUsageReader codexReader, claudeReader, kimiReader;
    private UsageSnapshot codex = UsageSnapshot.Waiting("Codex"), claude = UsageSnapshot.Waiting("Claude"), kimi = UsageSnapshot.Waiting("Kimi");
    private Task? polling;
    public MonitorService(AppSettings settings)
    {
        this.settings = settings;
        codexReader = new CodexReader(settings);
        claudeReader = settings.ClaudeSource == "StatusLine" ? new ClaudeStatusLineReader(settings) : new ClaudeSubscriptionReader(settings);
        kimiReader = new KimiUsageReader(settings);
    }
    public (UsageSnapshot Codex, UsageSnapshot Claude, UsageSnapshot Kimi) Snapshot { get { lock (gate) return (codex, claude, kimi); } }
    public void Start() => polling = Task.Run(PollAsync);
    public void RequestRefresh() { if (wake.CurrentCount == 0) try { wake.Release(); } catch (SemaphoreFullException) { } }
    public async Task RefreshAsync(CancellationToken ct)
    {
        await refreshLock.WaitAsync(ct);
        try { await Task.WhenAll(UpdateAsync(codexReader, 0, ct), UpdateAsync(claudeReader, 1, ct), UpdateAsync(kimiReader, 2, ct)); }
        finally { refreshLock.Release(); }
    }
    private async Task UpdateAsync(IUsageReader reader, int slot, CancellationToken ct)
    {
        UsageSnapshot result;
        try { result = await reader.ReadAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            string message = ex switch
            {
                UsageReadException usage => usage.Message,
                InvalidOperationException or InvalidDataException => ex.Message,
                OperationCanceledException => "Usage request timed out; retrying.",
                System.ComponentModel.Win32Exception w => $"Could not start Codex CLI (Windows error {w.NativeErrorCode}). Check CodexExecutable.",
                JsonException => "Usage data format changed or login file is incomplete.",
                _ => $"Usage connection failed ({ex.GetType().Name}); retrying."
            };
            var kind = ex is UsageReadException typed ? typed.Kind : UsageFailureKind.Unavailable;
            var retryAt = ex is UsageReadException retry ? retry.RetryAt : null;
            lock (gate) result = (slot switch { 0 => codex, 1 => claude, _ => kimi }).Fail(message, kind, retryAt);
        }
        lock (gate) { if (slot == 0) codex = result; else if (slot == 1) claude = result; else kimi = result; }
    }
    private async Task PollAsync()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await RefreshAsync(stop.Token);
                await wake.WaitAsync(TimeSpan.FromSeconds(settings.RefreshSeconds), stop.Token);
            }
        }
        catch (OperationCanceledException) { }
    }
    public async Task StopAsync()
    {
        stop.Cancel();
        if (polling != null) await polling;
    }
    public void Dispose() { stop.Dispose(); wake.Dispose(); refreshLock.Dispose(); }
}

public sealed class PanelWorker : IDisposable
{
    private readonly AppSettings settings;
    private readonly MonitorService monitor;
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim repaint = new(0, 1);
    private Task? running;
    private volatile bool reconnect;
    private volatile bool supportsBrightness;
    public bool SupportsBrightness => supportsBrightness;
    private long bytesSent, regionsSent;
    private string activeOrientation = "";
    private string status = "Looking for 3.5-inch LCD...";
    public string Status => Volatile.Read(ref status);
    public PanelWorker(AppSettings settings, MonitorService monitor) { this.settings = settings; this.monitor = monitor; }
    public void Start() => running = Task.Run(RunAsync);
    public void Reconnect() => reconnect = true;
    public void RequestRepaint() { if (repaint.CurrentCount == 0) try { repaint.Release(); } catch (SemaphoreFullException) { } }
    private async Task RunAsync()
    {
        using var lcd = new LcdProtocol();
        byte[]? previous = null;
        int brightness = -1;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (reconnect) { reconnect = false; lcd.Disconnect(); }
                    if (!lcd.IsConnected)
                    {
                        lcd.Connect(settings.ComPort, settings.BrightnessPercent);
                        supportsBrightness = lcd.SupportsBrightness;
                        previous = null; brightness = settings.BrightnessPercent;
                    }
                    if (brightness != settings.BrightnessPercent) { lcd.SetBrightness(settings.BrightnessPercent); brightness = settings.BrightnessPercent; }
                    var data = monitor.Snapshot;
                    string orientation = settings.Orientation;
                    using var bitmap = DashboardRenderer.Render(data.Codex, data.Claude, data.Kimi, DateTimeOffset.Now, settings.RefreshSeconds, orientation);
                    byte[] frame = DashboardRenderer.ToPanelRgb565(bitmap);
                    if (orientation != activeOrientation) previous = null;
                    foreach (var band in FrameDiff.ChangedBands(previous, frame))
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        lcd.DisplayBitmap(0, band.Y, 320, band.Height, frame.AsSpan(band.Y * 640, band.Height * 640).ToArray());
                        bytesSent += band.Height * 640;
                        regionsSent++;
                    }
                    previous = frame;
                    activeOrientation = orientation;
                    PublishStatus($"LCD streaming · {orientation} · {lcd.PortName} · {lcd.HelloStatus}");
                    await repaint.WaitAsync(TimeSpan.FromSeconds(5), stop.Token);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    lcd.Disconnect(); previous = null; supportsBrightness = false;
                    string reason = ex is UnauthorizedAccessException ? "Port is busy. Close the vendor LCD software." : ex is TimeoutException ? "Serial write timed out." : ex is IOException ? ex.Message : "USB connection failed.";
                    PublishStatus($"LCD offline · {reason} Retrying in 10s.");
                    await Task.Delay(TimeSpan.FromSeconds(10), stop.Token);
                }
            }
        }
        catch (OperationCanceledException) { }
    }
    private void PublishStatus(string message)
    {
        Volatile.Write(ref status, message);
        // A single overwritten local heartbeat enables diagnostics without desktop capture.
        // Contains transport state only, never credentials or subscription usage.
        try
        {
            string path = Path.Combine(AppSettings.DataDirectory, "lcd-status.json");
            string json = JsonSerializer.Serialize(new { ProcessId = Environment.ProcessId, UpdatedAt = DateTimeOffset.Now, Status = message, Orientation = activeOrientation, SupportsBrightness = supportsBrightness, BytesSent = bytesSent, RegionsSent = regionsSent });
            File.WriteAllText(path + ".tmp", json);
            File.Move(path + ".tmp", path, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    public async Task StopAsync() { stop.Cancel(); if (running != null) await running; }
    public void Dispose() { stop.Dispose(); repaint.Dispose(); }
}

public static class FrameDiff
{
    public static List<(int Y, int Height)> ChangedBands(byte[]? previous, byte[] current)
    {
        if (current.Length != 320 * 480 * 2 || (previous != null && previous.Length != current.Length)) throw new ArgumentException("Invalid frame size.");
        if (previous == null) return [(0, 480)];
        var result = new List<(int Y, int Height)>();
        int start = -1;
        for (int y = 0; y <= 480; y++)
        {
            bool changed = y < 480 && !current.AsSpan(y * 640, 640).SequenceEqual(previous.AsSpan(y * 640, 640));
            if (changed && start < 0) start = y;
            if (!changed && start >= 0) { result.Add((start, y - start)); start = -1; }
        }
        return result;
    }
}
