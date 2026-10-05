using System.Text.Json;

namespace LcdPanelApp;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool windowsStartup = args.Contains("--startup");
        if (windowsStartup)
        {
            StartupTrace.Write("Process started; waiting 20 seconds for Windows and USB devices");
            Thread.Sleep(TimeSpan.FromSeconds(20));
            StartupTrace.Write("Delay complete; starting dashboard");
        }
        try
        {
            if (args.Contains("--self-test")) return SelfTests.Run();
            if (args.Contains("--install-startup")) { StartupRegistration.Enable(); return 0; }
            if (args.Contains("--remove-startup")) { StartupRegistration.Disable(); return 0; }
            AppSettings settings = AppSettings.Load();
            if (args.Contains("--diagnose")) return DiagnoseAsync(settings, args.Contains("--lcd"), args.Contains("--landscape") || (!args.Contains("--portrait") && settings.Orientation == "Landscape")).GetAwaiter().GetResult();
            using var mutex = new Mutex(true, @"Local\CraigyBabyJ.AiUsageLcd", out bool first);
            if (!first) { MessageBox.Show("AI Usage LCD is already running. Open it from the system tray."); return 0; }
            Application.Run(new MainForm(settings));
            return 0;
        }
        catch (Exception ex)
        {
            if (windowsStartup) StartupTrace.Write("Startup failed", ex);
            if (args.Contains("--diagnose") || args.Contains("--self-test"))
            {
                Directory.CreateDirectory("artifacts"); File.WriteAllText("artifacts/failure.txt", ex.GetType().Name + ": " + ex.Message); return 1;
            }
            MessageBox.Show(ex.Message, "AI Usage LCD could not start", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
    private static async Task<int> DiagnoseAsync(AppSettings settings, bool sendLcd, bool landscape)
    {
        Directory.CreateDirectory("artifacts");
        using var monitor = new MonitorService(settings);
        await monitor.RefreshAsync(CancellationToken.None);
        var data = monitor.Snapshot;
        string orientation = landscape ? "Landscape" : "Portrait";
        using var frame = DashboardRenderer.Render(data.Codex, data.Claude, data.Kimi, DateTimeOffset.Now, settings.RefreshSeconds, orientation);
        frame.Save(landscape ? "artifacts/landscape-preview.png" : "artifacts/live-preview.png");
        string lcdStatus = "Not requested";
        if (sendLcd)
        {
            using var mutex = new Mutex(true, @"Local\CraigyBabyJ.AiUsageLcd", out bool first);
            if (!first) throw new InvalidOperationException("Close the running dashboard before an LCD diagnostic.");
            using var lcd = new LcdProtocol(); lcd.Connect(settings.ComPort, settings.BrightnessPercent);
            lcd.DisplayBitmap(0, 0, 320, 480, DashboardRenderer.ToPanelRgb565(frame));
            lcdStatus = $"{lcd.PortName}: {lcd.HelloStatus}; 307200 RGB565 {(lcd.Protocol == PanelProtocol.Legacy ? "big-endian" : "little-endian")} bytes written";
        }
        File.WriteAllText(landscape ? "artifacts/landscape-diagnostics.json" : "artifacts/diagnostics.json", JsonSerializer.Serialize(new { CapturedAt = DateTimeOffset.Now, Orientation = orientation, Codex = data.Codex, Claude = data.Claude, Kimi = data.Kimi, Lcd = lcdStatus }, new JsonSerializerOptions { WriteIndented = true }));
        return data.Codex.IsError || data.Claude.IsError || data.Kimi.IsError ? 2 : 0;
    }
}
