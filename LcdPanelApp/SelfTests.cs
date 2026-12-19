using System.Text.Json;

namespace LcdPanelApp;

internal static class SelfTests
{
    public static int Run()
    {
        var passed = new List<string>();
        void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); passed.Add("PASS: " + name); }
        void Throws<T>(Action action, string name) where T : Exception
        {
            try { action(); } catch (T) { passed.Add("PASS: " + name); return; }
            throw new Exception("FAIL: " + name);
        }
        Check(LcdProtocol.PackCommand(0, 0, 319, 479, 197).SequenceEqual(new byte[] { 0, 0, 4, 253, 223, 197 }), "Inclusive full-frame command encoding");
        Check(LcdProtocol.ConvertToRgb565Le(new byte[] { 0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 255, 255, 255, 255, 255 }, 4, 1).SequenceEqual(new byte[] { 0, 248, 224, 7, 31, 0, 255, 255 }), "RGB565 little-endian red green blue white");
        Throws<ArgumentException>(() => LcdProtocol.ConvertToRgb565Le([], 2, 1), "Reject short BGRA input");
        using var lcd = new LcdProtocol();
        var transport = new FakeTransport();
        lcd.Initialize(transport, 65);
        Check(transport.Writes[0].All(b => b == 69) && transport.Writes[0].Length == 6, "HELLO is six raw 45 bytes");
        Check(transport.Writes[1].SequenceEqual(new byte[] { 0, 0, 0, 0, 0, 121, 100, 1, 64, 1, 224, 0, 0, 0, 0, 0 }), "Portrait 320x480 orientation packet");
        Check(transport.Writes[3].SequenceEqual(LcdProtocol.PackCommand(89, 0, 0, 0, 110)), "65 percent brightness uses inverted wire scale");
        lcd.SetBrightness(100); Check(transport.Writes[^1].SequenceEqual(LcdProtocol.PackCommand(0, 0, 0, 0, 110)), "100 percent brightness is brightest");
        lcd.DisplayBitmap(0, 0, 320, 480, new byte[307200]);
        Check(transport.Writes.TakeLast(120).All(x => x.Length == 2560) && transport.Flushes == 120, "Full frame uses 120 flushed 2560-byte chunks");
        Throws<ArgumentOutOfRangeException>(() => lcd.DisplayBitmap(319, 0, 2, 1, new byte[4]), "Reject out-of-panel rectangle");
        Throws<ArgumentException>(() => lcd.DisplayBitmap(0, 0, 2, 1, new byte[3]), "Reject incomplete frame before sending command");
        transport.FailWrite = true;
        Throws<IOException>(() => lcd.DisplayBitmap(0, 0, 1, 1, new byte[2]), "Propagate serial write failure");
        Check(!lcd.IsConnected && transport.Disposed, "Write failure disconnects transport");
        var bad = new FakeTransport { Reply = 2 };
        Throws<IOException>(() => lcd.Initialize(bad, 65), "Reject unknown handshake");
        Check(bad.Writes.Count == 1 && bad.Disposed, "Unknown panel receives no pixel commands");
        var partial = new FakeTransport { ReadSize = 2 }; lcd.Initialize(partial, 65);
        Check(lcd.HelloStatus.Contains("acknowledged"), "Accumulate fragmented HELLO response");
        lcd.Disconnect();
        var timeout = new FakeTransport { Timeout = true }; lcd.Initialize(timeout, 65);
        Check(lcd.IsConnected && lcd.HelloStatus.Contains("No HELLO"), "Support documented no-reply Rev A panel");
        Check(LcdProtocol.Identify(@"USB\VID_1A86&PID_5722\2017-2-25", "USB Serial Device (COM11)") == PanelProtocol.Legacy, "Identify the actual legacy panel by serial, not shared VID/PID");
        Check(LcdProtocol.Identify(@"USB\VID_1A86&PID_5722\USB35INCHIPSV2", "USB Serial Device (COM12)") == PanelProtocol.RevA, "Identify Rev A by its distinct USB serial");
        Check(LcdProtocol.Identify(@"USB\VID_1A86&PID_5722\UNKNOWN", "USB Serial Device (COM11)") == null, "Unknown shared VID/PID fails closed");
        Check(LcdProtocol.Identify(@"USB\VID_1A86&PID_CA21\CT21INCH", "XFZX") == null, "Never select unrelated larger display");
        Check(LcdProtocol.Identify(@"USB\VID_1A86&PID_5722\2017-2-25", "Turing UsbMonitor") == null, "Conflicting panel identities fail closed");
        var devices = new[] { new LcdDevice("COM11", PanelProtocol.Legacy), new LcdDevice("COM12", PanelProtocol.RevA) };
        Throws<IOException>(() => LcdProtocol.SelectDevice(devices, null), "Two known panels require explicit selection");
        Check(LcdProtocol.SelectDevice(devices, "com11")?.Protocol == PanelProtocol.Legacy, "Manual COM selection retains hardware-specific protocol");
        Check(LcdProtocol.SelectDevice(devices, "COM4") == null, "Manual selection cannot bypass identity validation");
        Check(SerialTransport.FlowControl(PanelProtocol.Legacy) == System.IO.Ports.Handshake.None && SerialTransport.FlowControl(PanelProtocol.RevA) == System.IO.Ports.Handshake.RequestToSend, "Legacy disables RTS/CTS while Rev A requires it");
        var legacy = new FakeTransport { ReadSize = 3 };
        lcd.Initialize(legacy, 65, PanelProtocol.Legacy);
        Check(legacy.Writes[0].SequenceEqual(new byte[] { 0xCA, 0x48, 0x45, 0x4C, 0x4C, 0x4F, 0, 0, 0, 0xCA }), "Legacy exact ten-byte HELLO");
        Check(legacy.Writes[1].SequenceEqual(new byte[] { 0xCE, 0xC8, 0, 0, 0, 0, 0, 0, 0, 0xCE }) && legacy.Writes[2].SequenceEqual(new byte[] { 0xCB, 0, 0, 0, 0, 0, 0, 0, 0, 0xCB }), "Legacy exact INIT1 and INIT2");
        Check(legacy.Flushes == 3 && lcd.HelloStatus.Contains("10/10"), "Flush all legacy init packets and accumulate ten reply bytes");
        lcd.SetBrightness(100);
        Check(!lcd.SupportsBrightness && legacy.Writes.Count == 3, "Never send Rev A brightness or orientation to legacy panel");
        Check(LcdProtocol.MakeLegacyWindow(0, 0, 320, 480).SequenceEqual(new byte[] { 0xCC, 0, 0, 0, 0, 1, 63, 1, 223, 0xCC }), "Legacy full-frame inclusive window encoding");
        byte[] colors = [0, 248, 224, 7, 31, 0, 255, 255];
        lcd.DisplayBitmap(10, 20, 4, 1, colors);
        Check(legacy.Writes[3].SequenceEqual(new byte[] { 0xCC, 0, 10, 0, 20, 0, 13, 0, 20, 0xCC }), "Legacy partial-window coordinates and framing");
        Check(legacy.Writes[4].SequenceEqual(new byte[] { 248, 0, 7, 224, 0, 31, 255, 255 }), "Legacy pixels transmitted as RGB565 big-endian");
        Check(colors.SequenceEqual(new byte[] { 0, 248, 224, 7, 31, 0, 255, 255 }), "Legacy conversion leaves cached comparison frame unchanged");
        lcd.DisplayBitmap(0, 0, 320, 480, new byte[307200]);
        Check(legacy.Writes.Count == 7 && legacy.Writes[^1].Length == 307200 && legacy.Flushes == 7, "Legacy full-frame payload is one contiguous flushed write without repeated init");
        Throws<ArgumentOutOfRangeException>(() => lcd.DisplayBitmap(0, 479, 1, 2, new byte[4]), "Legacy also rejects out-of-bounds regions");
        legacy.FailWrite = true;
        Throws<IOException>(() => lcd.DisplayBitmap(0, 0, 1, 1, new byte[2]), "Legacy disconnect error propagates");
        Check(!lcd.IsConnected && legacy.Disposed, "Legacy failure invalidates the transport");
        var recovered = new FakeTransport();
        lcd.Initialize(recovered, 65, PanelProtocol.Legacy);
        Check(lcd.IsConnected && recovered.Writes.Count == 3, "Legacy reconnect repeats complete initialization");
        byte[] before = new byte[307200], after = new byte[307200];
        Check(FrameDiff.ChangedBands(null, after).SequenceEqual(new[] { (0, 480) }), "Initial/reconnect always sends full frame");
        Check(FrameDiff.ChangedBands(before, after).Count == 0, "Identical frames send no bytes");
        after[10 * 640] = 1; after[11 * 640] = 1; after[479 * 640] = 1;
        Check(FrameDiff.ChangedBands(before, after).SequenceEqual(new[] { (10, 2), (479, 1) }), "Merge adjacent dirty rows including last row");
        DateTimeOffset now = DateTimeOffset.Parse("2026-08-28T18:00:00Z");
        using var c = JsonDocument.Parse("""{"rateLimits":{"primary":{"usedPercent":12,"windowDurationMins":300,"resetsAt":1790000000},"secondary":{"usedPercent":44,"windowDurationMins":10080,"resetsAt":1790000000},"planType":"pro"}}""");
        var codex = UsageParser.Codex(c.RootElement, now);
        Check(codex.Plan == "pro" && codex.Windows[0].Label == "5-hour" && codex.Windows[1].Label == "Weekly" && codex.Windows[1].UsedPercent == 44, "Parse Codex subscription windows without token estimates");
        using var one = JsonDocument.Parse("""{"rateLimits":{"primary":{"usedPercent":5,"windowDurationMins":10080},"secondary":null}}""");
        Check(UsageParser.Codex(one.RootElement, now).Windows.Single().Label == "Weekly", "Weekly-only plan is not mislabeled as 5-hour");
        var codexLogin = CodexReader.CreateInteractiveLoginProcess(@"C:\Codex Folder\codex.exe");
        Check(codexLogin.UseShellExecute && codexLogin.Arguments == "/k \"\"C:\\Codex Folder\\codex.exe\" login\"", "Codex repair sign-in passes a correctly quoted official login command without using an API key");
        var claude = new UsageSnapshot("Claude", "Subscription", [new("5-hour", 3, now.AddHours(5)), new("Weekly", 29, now.AddDays(5))], now, "Synthetic status-line fixture");
        var kimi = new UsageSnapshot("Kimi", "LEVEL_INTERMEDIATE", [new("5-hour", 8, now.AddHours(4).AddMinutes(12)), new("Weekly", 33, now.AddDays(6))], now, "Synthetic kimi fixture");
        var stale = claude.Fail("Offline");
        Check(stale.IsStale(now, 120) && stale.Windows[1].UsedPercent == 29 && stale.UpdatedAt == now, "Failures retain last-known values with stale marker");
        Check(claude.IsStale(now.AddMinutes(7), 120), "Old readings expire even without a reported error");
        Check(DashboardRenderer.ResetText(now.AddMinutes(-1), now).Contains("awaiting"), "Past reset does not fabricate zero usage");
        Directory.CreateDirectory("artifacts");
        using var frame = DashboardRenderer.Render(codex, claude, kimi, now, 120);
        Check(DashboardRenderer.ToRgb565(frame).Length == 307200, "Renderer creates exact full-frame payload");
        frame.Save("artifacts/test-preview.png");
        using var landscape = DashboardRenderer.RenderLandscape(codex, claude, kimi, now, 120);
        Check(landscape.Width == 480 && landscape.Height == 320, "Landscape layout is a native 480x320 frame");
        landscape.Save("artifacts/test-landscape.png");
        using (var apiLandscape = DashboardRenderer.RenderLandscape(codex with { ApiSpend = "$0.00", ApiSpendMonth = "$12.34" }, claude, kimi, now, 120))
            apiLandscape.Save("artifacts/test-api-landscape.png");
        using var staleLandscape = DashboardRenderer.RenderLandscape(codex.Fail("Offline"), claude.Fail("Offline"), kimi.Fail("Offline"), now, 120);
        staleLandscape.Save("artifacts/test-landscape-stale.png");
        landscape.RotateFlip(RotateFlipType.Rotate270FlipNone);
        Check(landscape.Width == 320 && landscape.Height == 480 && DashboardRenderer.ToRgb565(landscape).Length == 307200, "Landscape rotates to exact legacy wire dimensions without orientation commands");
        TestOrientation(Check, Throws<IOException>, codex, claude, kimi, now);
        var crowded = codex with { Windows = [new("5-hour", 99.9, now.AddHours(23).AddMinutes(59)), new("Weekly", 100, now.AddDays(6).AddHours(23))] };
        using var crowdedFrame = DashboardRenderer.Render(crowded, claude, kimi, now, 120);
        crowdedFrame.Save("artifacts/test-large-text.png");
        using (var measure = Graphics.FromImage(crowdedFrame))
        using (var percentFont = new Font("Segoe UI", 22, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var resetFont = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var creditsFont = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            Check(measure.MeasureString("99.9%", percentFont).Width <= 136, "Enlarged fractional percentage fits its LCD column");
            Check(measure.MeasureString("23h 59m · Wed 23:59", resetFont).Width <= 136, "Compact reset text fits the LCD column");
            Check(measure.MeasureString(DashboardRenderer.CompactReset(now.AddMinutes(90), now), resetFont).Width <= 130, "Landscape compact reset text fits the narrow card");
            Check(measure.MeasureString("Credits £-23.00", creditsFont).Width <= 140, "Credits balance fits the narrow landscape card");
            Check(measure.MeasureString("Credits Unlimited", creditsFont).Width <= 140, "Unlimited credits label fits the narrow landscape card");
        }
        using var errorFrame = DashboardRenderer.Render(codex.Fail("Offline"), UsageSnapshot.Waiting("Claude").Fail("Login required"), kimi, now, 120);
        errorFrame.Save("artifacts/test-offline.png");
        bool HasNotice(Bitmap bitmap)
        {
            for (int y = 148; y < 160; y++)
                for (int x = 26; x < 292; x++)
                    if (bitmap.GetPixel(x, y).ToArgb() != DashboardRenderer.Card.ToArgb()) return true;
            return false;
        }
        Check(!HasNotice(frame), "Fresh LCD cards omit redundant update timestamps");
        Check(HasNotice(errorFrame), "Stale LCD warning remains visible without normal update timestamps");
        var limited = UsageSnapshot.Waiting("Claude").Fail("Rate limited", UsageFailureKind.RateLimited, now.AddMinutes(5));
        Check(DashboardRenderer.UnavailableHeading(limited) == "RATE LIMITED", "429 is never presented as a sign-in failure");
        Check(DashboardRenderer.UnavailableHeading(UsageSnapshot.Waiting("Claude").Fail("Offline")) == "TEMPORARILY OFFLINE", "Network errors do not request a new login");
        Check(DashboardRenderer.UnavailableHeading(UsageSnapshot.Waiting("Claude").Fail("Unauthorized", UsageFailureKind.Authentication)) == "SIGN-IN REQUIRED", "Only authentication failures request sign-in");
        using (var withCredits = JsonDocument.Parse("""{"rateLimits":{"primary":{"usedPercent":12,"windowDurationMins":300,"resetsAt":1790000000},"secondary":{"usedPercent":44,"windowDurationMins":10080,"resetsAt":1790000000},"planType":"plus","credits":{"hasCredits":true,"unlimited":false,"balance":"468.7479400000"}}}"""))
            Check(UsageParser.Codex(withCredits.RootElement, now).Credits == "469", "Codex purchased-credit balance rounds to whole credits");
        Check(UsageParser.Codex(c.RootElement, now).Credits == null, "Accounts without credits show no balance line");
        using (var unlimited = JsonDocument.Parse("""{"rateLimits":{"primary":{"usedPercent":1,"windowDurationMins":300},"credits":{"hasCredits":true,"unlimited":true,"balance":"0"}}}"""))
            Check(UsageParser.Codex(unlimited.RootElement, now).Credits == "Unlimited", "Unlimited credit accounts are labelled, not numbered");
        long todayStart = new DateTimeOffset(now.LocalDateTime.Date, now.Offset).ToUnixTimeSeconds();
        string apiCostsJson = JsonSerializer.Serialize(new { data = new object[]
        {
            new { start_time = todayStart, results = new[] { new { amount = new { value = 0.06, currency = "usd" } }, new { amount = new { value = 1.2, currency = "usd" } } } },
            new { start_time = 0L, results = new[] { new { amount = new { value = 2.0, currency = "usd" } } } }
        }});
        using (var apiCosts = JsonDocument.Parse(apiCostsJson))
        {
            var summary = OpenAiApiCosts.ParseSummary(apiCosts.RootElement, now);
            Check(summary?.Today == "$1.26" && summary.Month == "$3.26", "OpenAI organisation costs report today and month-to-date spend");
        }
        using (var emptyApiCosts = JsonDocument.Parse("""{"data":[]}"""))
            Check(OpenAiApiCosts.ParseSummary(emptyApiCosts.RootElement, now)?.Today == "$0.00", "A valid OpenAI costs response with no activity shows zero spend");
        var protectedSettings = new AppSettings(); protectedSettings.SetOpenAiAdminKey("sk-admin-example");
        Check(protectedSettings.GetOpenAiAdminKey() == "sk-admin-example" && !protectedSettings.OpenAiAdminKeyProtected.Contains("sk-admin-example"), "OpenAI admin key is protected for the current Windows user");
        using (var withExtra = JsonDocument.Parse("""{"five_hour":{"utilization":3.5,"resets_at":"2026-08-28T23:00:00+01:00"},"seven_day":{"utilization":29},"extra_usage":{"is_enabled":true,"monthly_limit":2000,"used_credits":2023.0,"currency":"GBP","decimal_places":2}}"""))
            Check(UsageParser.Claude(withExtra.RootElement, "pro", now).Credits == "£-23.00", "Claude top-up balance shows the true signed remainder");
        using (var disabledExtra = JsonDocument.Parse("""{"five_hour":{"utilization":3.5},"seven_day":{"utilization":29},"extra_usage":{"is_enabled":false,"monthly_limit":2000,"used_credits":2023.0,"currency":"GBP","decimal_places":2}}"""))
            Check(UsageParser.Claude(disabledExtra.RootElement, "pro", now).Credits == null, "Disabled Claude top-ups omit the balance line instead of showing a permanent zero");
        var knownLimited = claude.Fail("Throttled", UsageFailureKind.RateLimited, now.AddMinutes(5));
        Check(knownLimited.IsStale(now, 120) && knownLimited.Windows[0].UsedPercent == 3 && knownLimited.RetryAt == now.AddMinutes(5), "Throttling retains known usage with stale and retry metadata");
        using var limitedFrame = DashboardRenderer.Render(codex, limited, kimi, now, 120);
        limitedFrame.Save("artifacts/test-rate-limited.png");
        Check(StartupRegistration.ShortcutPath.EndsWith(StartupRegistration.ShortcutFileName) && StartupRegistration.StartupArguments == "--tray --startup", "Windows Startup shortcut uses the tray and observable startup arguments");
        Check(MainForm.ShouldHideOnClose(CloseReason.UserClosing, false) && !MainForm.ShouldHideOnClose(CloseReason.WindowsShutDown, false) && !MainForm.ShouldHideOnClose(CloseReason.UserClosing, true), "Window X hides to tray while tray Exit and Windows shutdown still terminate cleanly");
        string testShortcut = Path.GetFullPath(Path.Combine("artifacts", $"startup-shortcut-{Guid.NewGuid():N}.lnk"));
        StartupRegistration.CreateShortcut(testShortcut, Environment.ProcessPath!);
        Check(File.Exists(testShortcut) && new FileInfo(testShortcut).Length > 0, "Windows Startup shortcut is created atomically for a spaced executable path");
        File.Delete(testShortcut);
        string startupTrace = Path.GetFullPath(Path.Combine("artifacts", $"startup-trace-{Guid.NewGuid():N}.json"));
        StartupTrace.Write("Synthetic test", path: startupTrace);
        using (var trace = JsonDocument.Parse(File.ReadAllText(startupTrace)))
            Check(trace.RootElement.GetProperty("Status").GetString() == "Synthetic test" && trace.RootElement.GetProperty("ProcessId").GetInt32() == Environment.ProcessId, "Startup attempt record is written atomically with process evidence");
        File.Delete(startupTrace);
        string credentialFixture = Path.GetFullPath(Path.Combine("artifacts", $"claude-credential-{Guid.NewGuid():N}.json"));
        long futureExpiry = now.AddHours(1).ToUnixTimeMilliseconds();
        File.WriteAllText(credentialFixture, JsonSerializer.Serialize(new { claudeAiOauth = new { accessToken = "access-secret", refreshToken = "refresh-secret", expiresAt = futureExpiry, scopes = new[] { "user:profile", "user:inference" }, subscriptionType = "pro" } }));
        ClaudeOauthCredential credential = ClaudeCredentialRefresher.LoadAsync(credentialFixture, CancellationToken.None).Result;
        Check(credential.Plan == "pro" && credential.Scopes.Length == 2 && !ClaudeCredentialRefresher.NeedsRefresh(credential, now), "Claude OAuth metadata is validated without exposing token contents");
        var refreshProcess = ClaudeCredentialRefresher.CreateRenewalProcess(@"C:\Claude Folder\claude.exe", @"C:\Claude Folder");
        Check(!refreshProcess.UseShellExecute && refreshProcess.WorkingDirectory == @"C:\Claude Folder" && refreshProcess.ArgumentList.Count == 0 && refreshProcess.RedirectStandardInput, "Automatic Claude renewal starts a real local Claude Code session without copying or transmitting its refresh token");
        var interactiveLogin = ClaudeCredentialRefresher.CreateInteractiveLoginProcess(@"C:\Claude Folder\claude.exe");
        Check(interactiveLogin.UseShellExecute && interactiveLogin.Arguments == "/k \"\"C:\\Claude Folder\\claude.exe\" auth login --claudeai\"", "Claude repair sign-in passes a correctly quoted official login command without using a saved token");
        File.Delete(credentialFixture);
        TestClaudeFeed(Check, now);
        TestClaudeSubscription(Check, now);
        TestKimi(Check, now);
        File.WriteAllLines("artifacts/self-tests.txt", passed.Append($"{passed.Count} tests passed."));
        return 0;
    }
    private static void TestOrientation(Action<bool, string> check, Action<Action, string> throws, UsageSnapshot codex, UsageSnapshot claude, UsageSnapshot kimi, DateTimeOffset now)
    {
        var originalContext = SynchronizationContext.Current;
        string path = Path.GetFullPath(Path.Combine("artifacts", $"orientation-test-{Guid.NewGuid():N}.json"));
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>("{}")!; settings.Normalize();
            check(settings.Orientation == "Landscape", "New and older settings without orientation default to landscape");
            settings.Orientation = "portrait"; settings.SaveTo(path);
            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path))!; loaded.Normalize();
            check(loaded.Orientation == "Portrait", "Portrait choice normalizes and survives saved settings reload");
            settings.Orientation = "invalid"; settings.Normalize();
            check(settings.Orientation == "Landscape", "Invalid orientation falls back to landscape");
            using var view = DashboardRenderer.Render(codex, claude, kimi, now, 120, "Landscape");
            byte[] wire = DashboardRenderer.ToPanelRgb565(view);
            check(view.Size == new Size(480, 320) && wire.Length == 307200, "Wire conversion preserves upright landscape preview and payload size");
            using var manual = (Bitmap)view.Clone(); manual.RotateFlip(RotateFlipType.Rotate270FlipNone);
            check(wire.SequenceEqual(DashboardRenderer.ToRgb565(manual)), "Shared live LCD conversion matches the approved clockwise screen orientation");
            using var portrait = DashboardRenderer.Render(codex, claude, kimi, now, 120, "Portrait");
            check(DashboardRenderer.ToPanelRgb565(portrait).SequenceEqual(DashboardRenderer.ToRgb565(portrait)), "Portrait wire conversion remains unchanged");
            bool failSave = false;
            using var form = new MainForm(settings, () => { if (failSave) throw new IOException("Synthetic save failure"); settings.SaveTo(path); }, startServices: false);
            var selector = (ComboBox)form.Controls.Find("OrientationSelector", false).Single();
            var preview = (PictureBox)form.Controls.Find("LcdPreview", false).Single();
            selector.SelectedItem = "Portrait";
            check(settings.Orientation == "Portrait" && preview.Image!.Size == new Size(320, 480), "Real layout selector changes desktop preview to portrait");
            check(JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path))!.Orientation == "Portrait", "Layout selector saves immediately without needing Save settings");
            selector.SelectedItem = "Landscape";
            check(settings.Orientation == "Landscape" && preview.Image!.Size == new Size(480, 320), "Real layout selector switches back to landscape");
            form.RenderWindowPreview("artifacts/test-app-landscape.png");
            using (var iconBitmap = form.Icon!.ToBitmap())
                check(iconBitmap.GetPixel(10, 11).ToArgb() == DashboardRenderer.CodexColor.ToArgb() && iconBitmap.GetPixel(20, 11).ToArgb() == DashboardRenderer.ClaudeColor.ToArgb(), "Window icon contains the custom mint and peach dashboard artwork");
            using (var iconBitmap = form.TrayIcon.ToBitmap())
                check(iconBitmap.GetPixel(10, 11).ToArgb() == DashboardRenderer.CodexColor.ToArgb(), "System tray uses the custom application artwork");
            using (var executableIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!))
            using (var iconBitmap = executableIcon!.ToBitmap())
            {
                // Shell extraction follows process DPI and can return 48px, not 32px.
                int x = iconBitmap.Width * 10 / 32, y = iconBitmap.Height * 11 / 32;
                check(iconBitmap.GetPixel(x, y).ToArgb() == DashboardRenderer.CodexColor.ToArgb(), "Built EXE exposes the custom icon to Windows Explorer");
            }
            bool allIconSizes = true;
            foreach (int size in new[] { 16, 20, 24, 32, 40, 48, 64, 128 })
            { using var icon = AppAppearance.LoadIcon(size); allIconSizes &= icon.Width == size && icon.Height == size; }
            check(allIconSizes, "Embedded icon loads tray and taskbar sizes from 16 through 128 pixels");
            using (var iconStream = typeof(AppAppearance).Assembly.GetManifestResourceStream("LcdPanelApp.Assets.app.ico")!)
            using (var reader = new BinaryReader(iconStream))
            {
                iconStream.Position = 6 + 8 * 16 + 8;
                int length = reader.ReadInt32(), offset = reader.ReadInt32(); iconStream.Position = offset;
                using var png = new MemoryStream(reader.ReadBytes(length)); using var largeIcon = Image.FromStream(png);
                check(largeIcon.Size == new Size(256, 256), "ICO includes a decodable 256px Explorer image");
            }
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                check(AppAppearance.ApplyTitleBar(form.Handle), "Windows DWM accepts native dark title-bar, caption, text and border attributes");
            }
            selector.SelectedItem = "Portrait";
            form.RenderWindowPreview("artifacts/test-app-portrait.png");
            failSave = true;
            throws(() => selector.SelectedItem = "Landscape", "Layout save failure is surfaced without silently applying unsaved choice");
            check(settings.Orientation == "Portrait" && (string)selector.SelectedItem! == "Portrait" && preview.Image!.Width == 320, "Failed layout save restores selector, setting and preview");
        }
        finally { SynchronizationContext.SetSynchronizationContext(originalContext); File.Delete(path); File.Delete(path + ".tmp"); }
    }
    private static void TestClaudeFeed(Action<bool, string> check, DateTimeOffset now)
    {
        string path = Path.GetFullPath(Path.Combine("artifacts", $"feed-test-{Guid.NewGuid():N}.json"));
        var clock = now;
        string revision = "test-account-revision";
        var reader = new ClaudeStatusLineReader(path, () => revision, () => clock);
        UsageSnapshot Read() => reader.ReadAsync(CancellationToken.None).GetAwaiter().GetResult();
        var feed = new ClaudeStatusLineReader.Feed(1, now, revision, [new("5-hour", 23.5, now.AddHours(5)), new("Weekly", 41.2, now.AddDays(7))]);
        void Save(ClaudeStatusLineReader.Feed state) => File.WriteAllText(path, JsonSerializer.Serialize(state));
        try
        {
            check(Read().Failure == UsageFailureKind.WaitingForActivity, "Missing Claude feed waits for activity without requesting login");
            check(DashboardRenderer.UnavailableHeading(Read()) == "WAITING FOR CLAUDE CODE", "LCD waiting state names the required local source");
            using (var frame = DashboardRenderer.Render(UsageSnapshot.Waiting("Codex"), Read(), UsageSnapshot.Waiting("Kimi"), now, 120)) frame.Save("artifacts/test-waiting-feed.png");
            Save(feed);
            var first = Read();
            check(!first.IsError && first.Windows[0].UsedPercent == 23.5 && first.Windows[1].ResetsAt == now.AddDays(7), "Read fractional documented quotas and Unix-converted reset times");
            check(first.Plan == "Subscription", "Status-line feed does not invent a subscription tier");
            clock = now.AddMinutes(2);
            check(Read().UpdatedAt == now && !Read().IsStale(clock, 120), "Two-minute local reads preserve source age");
            clock = now.AddMinutes(7);
            check(Read().IsStale(clock, 120), "Idle Claude data is visibly stale after six minutes");
            check(new ClaudeStatusLineReader(path, () => revision, () => clock).ReadAsync(CancellationToken.None).Result.UpdatedAt == now, "Restart retains cache timestamp instead of making old quotas fresh");
            revision = "other-sign-in";
            check(Read().Windows.Length == 0, "Changed credential metadata cannot show old login quotas");
            revision = feed.CredentialRevision;
            clock = now.AddHours(5);
            check(Read().Windows is [{ Label: "Weekly" }], "Expired five-hour window disappears without fabricating zero");
            clock = now.AddDays(7);
            check(Read().Failure == UsageFailureKind.WaitingForActivity, "All expired windows wait for new session data");
            clock = now;
            Save(feed with { Windows = [new("Weekly", 0, now.AddDays(7))] });
            check(Read().Windows is [{ Label: "Weekly", UsedPercent: 0 }], "Weekly-only and genuine zero values are valid");
            Save(feed with { Windows = [new("5-hour", 101, now.AddHours(5))] });
            check(Read().IsError && Read().Windows.Length == 0, "Out-of-range cached usage fails closed");
            Save(feed with { Windows = [feed.Windows[0], feed.Windows[0]] });
            check(Read().IsError, "Duplicate quota windows are rejected");
            Save(feed with { CapturedAt = now.AddHours(1) });
            check(Read().IsError, "Future cache timestamp cannot appear fresh");
            Save(feed with { SchemaVersion = 99 });
            check(Read().IsError, "Unknown feed schema fails closed");
            File.WriteAllText(path, "{broken");
            check(Read().IsError, "Incomplete JSON cannot replace the display with invented values");
            Save(feed);
            check(!Read().IsError, "Reader recovers automatically on the next valid feed");
            var defaults = new AppSettings(); defaults.Normalize();
            check(defaults.RefreshSeconds == 120, "Both provider readers retain a two-minute default interval");
            // Exercise the real Node writer -> C# reader contract in an isolated file.
            // This is synthetic input only; nothing is written to the live feed.
            var start = new System.Diagnostics.ProcessStartInfo("node.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("-e");
            start.ArgumentList.Add("const h=require(process.argv[1]); const d=new Date(process.argv[3]); h.capture({rate_limits:{five_hour:{used_percentage:7.5,resets_at:d.getTime()/1000+18000}}},process.argv[2],h.credentialRevision(),d);");
            start.ArgumentList.Add(Path.GetFullPath("integration/claude-statusline.cjs"));
            start.ArgumentList.Add(path);
            start.ArgumentList.Add(now.ToString("O"));
            using var process = System.Diagnostics.Process.Start(start)!;
            if (!process.WaitForExit(10000)) { process.Kill(true); throw new Exception("Node feed contract test timed out."); }
            check(process.ExitCode == 0, "Real status-line helper writes the isolated contract fixture");
            var contract = new ClaudeStatusLineReader(path, ClaudeStatusLineReader.CredentialRevision, () => now).ReadAsync(CancellationToken.None).Result;
            check(!contract.IsError && contract.Windows[0].UsedPercent == 7.5, "Node and C# agree on cache schema and credential metadata revision");
        }
        finally { File.Delete(path); }
    }
    private static void TestClaudeSubscription(Action<bool, string> check, DateTimeOffset now)
    {
        string path = Path.GetFullPath(Path.Combine("artifacts", $"subscription-test-{Guid.NewGuid():N}.json"));
        DateTimeOffset clock = now;
        string revision = "account-a";
        int calls = 0;
        Exception? failure = null;
        bool rotateDuringFetch = false;
        var settings = new AppSettings();
        Task<UsageSnapshot> Fetch(CancellationToken ct)
        {
            calls++;
            if (rotateDuringFetch) revision = $"account-rotated-{calls}";
            if (failure != null) throw failure;
            return Task.FromResult(new UsageSnapshot("Claude", "pro", [new("5-hour", 15, clock.AddHours(5)), new("Weekly", 44, clock.AddDays(5))], clock, "Synthetic subscription"));
        }
        ClaudeSubscriptionReader Reader() => new(settings, path, Fetch, () => revision, () => clock);
        UsageSnapshot Read() => Reader().ReadAsync(CancellationToken.None).GetAwaiter().GetResult();
        try
        {
            var result = Read();
            check(calls == 1 && result.Plan == "pro", "Subscription default fetches account quotas without terminal activity");
            clock = now.AddSeconds(299); result = Read();
            check(calls == 1 && result.UpdatedAt == now, "Manual refresh and restart cannot bypass five-minute Claude cadence");
            clock = now.AddSeconds(300); result = Read();
            check(calls == 2 && result.UpdatedAt == clock, "Claude becomes eligible exactly after five minutes");
            rotateDuringFetch = true; clock = clock.AddSeconds(300); result = Read();
            check(!result.IsError && result.UpdatedAt == clock, "Credential rotation during a successful Claude read keeps the fresh dashboard value");
            rotateDuringFetch = false;
            rotateDuringFetch = true; failure = new UsageReadException("Synthetic 429", UsageFailureKind.RateLimited, clock);
            clock = clock.AddSeconds(300); result = Read();
            check(calls == 4 && result.Failure == UsageFailureKind.RateLimited && result.RetryAt == clock.AddMinutes(5), "Credential rotation preserves a 429 state and imposes five-minute backoff");
            rotateDuringFetch = false;
            check(result.IsStale(clock, 120) && result.Windows[0].UsedPercent == 15, "Rate limit preserves last known subscription reading as stale");
            var retry = result.RetryAt!.Value;
            clock = retry.AddSeconds(-1); Read();
            check(calls == 4, "Persisted cooldown survives repeated reader construction");
            clock = retry; result = Read();
            check(calls == 5 && result.RetryAt == clock.AddMinutes(10), "Repeated rate limits double the cooldown");
            clock = result.RetryAt!.Value;
            failure = new UsageReadException("Synthetic 429", UsageFailureKind.RateLimited, clock.AddHours(2));
            result = Read();
            check(result.RetryAt == clock.AddHours(2), "Provider Retry-After longer than local backoff is respected");
            revision = "account-b";
            int before = calls; result = Read();
            check(result.Windows.Length == 0 && calls == before, "Changed login hides old quotas without bypassing cooldown");
            clock = result.RetryAt!.Value; failure = null; result = Read();
            check(!result.IsError && result.Plan == "pro", "Successful read recovers after cooldown");
            clock = clock.AddSeconds(300); failure = new UsageReadException("Synthetic 429", UsageFailureKind.RateLimited);
            result = Read();
            check(result.RetryAt == clock.AddMinutes(5), "Success resets the escalating rate-limit count");
            clock = result.RetryAt!.Value; failure = new UsageReadException("Synthetic 401", UsageFailureKind.Authentication);
            check(Read().Failure == UsageFailureKind.Authentication, "Only real authentication failure requests renewed sign-in");
            failure = null; File.WriteAllText(path, "{invalid"); before = calls;
            result = Read();
            check(calls == before + 1 && !result.IsError, "Corrupt Claude scheduling cache is discarded and refreshed");
            using var json = JsonDocument.Parse("""{"five_hour":{"utilization":3.5,"resets_at":"2026-08-28T23:59:59+01:00"},"seven_day":{"utilization":29}}""");
            var parsed = UsageParser.Claude(json.RootElement, "pro", now);
            check(parsed.Windows[0].UsedPercent == 3.5 && parsed.Windows[0].ResetsAt!.Value.Offset == TimeSpan.FromHours(1), "Subscription parser preserves fractional quota and reset offset");
            using var invalid = JsonDocument.Parse("""{"five_hour":{"utilization":-1},"seven_day":{"utilization":101}}""");
            try { UsageParser.Claude(invalid.RootElement, "pro", now); throw new Exception("Invalid quota accepted"); }
            catch (InvalidDataException) { check(true, "Invalid subscription percentages never become fabricated zeroes"); }
            check(settings.ClaudeSource == "Subscription" && settings.RefreshSeconds == 120, "Desktop cadence stays at 120 seconds while Claude subscription polling is capped at five minutes");
        }
        finally { File.Delete(path); File.Delete(path + ".lock"); File.Delete(path + ".tmp"); }
    }
    private static void TestKimi(Action<bool, string> check, DateTimeOffset now)
    {
        string path = Path.GetFullPath(Path.Combine("artifacts", $"kimi-test-{Guid.NewGuid():N}.json"));
        DateTimeOffset clock = now;
        string revision = "key-a";
        int calls = 0;
        Exception? failure = null;
        var settings = new AppSettings();
        Task<UsageSnapshot> Fetch(CancellationToken ct)
        {
            calls++;
            if (failure != null) throw failure;
            return Task.FromResult(new UsageSnapshot("Kimi", "LEVEL_INTERMEDIATE", [new("5-hour", 8, clock.AddHours(4)), new("Weekly", 33, clock.AddDays(6))], clock, "Synthetic kimi"));
        }
        KimiUsageReader Reader() => new(settings, path, Fetch, () => revision, () => clock);
        UsageSnapshot Read() => Reader().ReadAsync(CancellationToken.None).GetAwaiter().GetResult();
        try
        {
            var result = Read();
            check(calls == 1 && result.Plan == "LEVEL_INTERMEDIATE" && result.Windows.Length == 2, "Kimi reader fetches membership quotas without terminal activity");
            clock = now.AddSeconds(299); Read();
            check(calls == 1, "Kimi manual refresh and restart cannot bypass the five-minute cadence");
            clock = now.AddSeconds(300); result = Read();
            check(calls == 2 && result.UpdatedAt == clock, "Kimi becomes eligible exactly after five minutes");
            failure = new UsageReadException("Synthetic 429", UsageFailureKind.RateLimited, clock);
            clock = clock.AddSeconds(300); result = Read();
            check(calls == 3 && result.Failure == UsageFailureKind.RateLimited && result.RetryAt == clock.AddMinutes(5), "Kimi 429 backs off five minutes and keeps the last reading");
            check(result.IsStale(clock, 120) && result.Windows[0].UsedPercent == 8, "Rate-limited Kimi reading is stale, not zeroed");
            clock = result.RetryAt!.Value; failure = null; result = Read();
            check(calls == 4 && !result.IsError, "Kimi recovers after the cooldown");
            revision = "key-b";
            int before = calls; result = Read();
            check(result.Windows.Length == 0 && calls == before, "Changed Kimi key hides old quotas without an extra request");
            File.WriteAllText(path, "{invalid"); result = Read();
            check(calls == before + 1 && !result.IsError, "Corrupt Kimi scheduling cache is discarded and refreshed");
            using (var doc = JsonDocument.Parse("""{"usage":{"used":"330","limit":"1000","resetTime":"2026-09-02T12:00:00+08:00"},"limits":[{"window":{"duration":300,"timeUnit":"TIME_UNIT_MINUTE"},"detail":{"used":"42","limit":"500","resetTime":"2026-08-29T02:00:00+08:00"}}],"user":{"membership":{"level":"LEVEL_INTERMEDIATE"}}}"""))
            {
                var parsed = UsageParser.Kimi(doc.RootElement, now);
                check(parsed.Provider == "Kimi" && parsed.Windows[0].Label == "5-hour" && Math.Abs(parsed.Windows[0].UsedPercent - 8.4) < 0.001 &&
                    parsed.Windows[1].Label == "Weekly" && parsed.Windows[1].UsedPercent == 33 && parsed.Windows[0].ResetsAt!.Value.Offset == TimeSpan.FromHours(8),
                    "Kimi parser reads string counts, fractional ratios and offset reset times");
            }
            using (var newPlan = JsonDocument.Parse("""{"limits":[{"window":{"duration":300,"timeUnit":"TIME_UNIT_MINUTE"},"detail":{"used":"10","limit":"500","resetTime":"2026-08-29T02:00:00+08:00"}}]}"""))
            {
                var fiveHourOnly = UsageParser.Kimi(newPlan.RootElement, now);
                check(fiveHourOnly.Windows is [{ Label: "5-hour" }] && fiveHourOnly.Plan == "Subscription", "Weekly-free plans show only the rolling window without inventing a tier");
            }
            using (var burst = JsonDocument.Parse("""{"limits":[{"window":{"duration":300,"timeUnit":"TIME_UNIT_MINUTE"},"detail":{"used":"600","limit":"500","resetTime":"2026-08-29T02:00:00+08:00"}}]}"""))
                check(UsageParser.Kimi(burst.RootElement, now).Windows[0].UsedPercent == 100, "Bursts past a soft limit clamp to a full bar instead of vanishing");
            using (var codeOnly = JsonDocument.Parse("""{"usages":{"limit_month_code":{"used_ratio":0.4,"reset_time":"2026-11-05T00:00:00Z"}}}"""))
                check(UsageParser.Kimi(codeOnly.RootElement, now).Windows is [{ Label: "Monthly", UsedPercent: 40 }], "Code-only accounts fall back to the code monthly pool");
            using (var desktopGateway = JsonDocument.Parse("""{"totalQuota":{"limit":"1000","remaining":"670","resetTime":"2026-12-05T00:00:00Z"}}"""))
                check(UsageParser.Kimi(desktopGateway.RootElement, now).Windows is [{ Label: "Quota", UsedPercent: 33 }], "Kimi desktop gateway total quota is displayed when rolling windows are absent");
            check(KimiUsageReader.UsageEndpointFromConfig("base_url = \"https://agent-gw.kimi.com/coding/v1\"") == "https://agent-gw.kimi.com/coding/v1/usages", "Kimi desktop gateway endpoint follows its configured base URL");
            using (var newShape = JsonDocument.Parse("""{"limits":[{"window":{"duration":300,"timeUnit":"TIME_UNIT_MINUTE"},"detail":{"limit":"100","remaining":"30","resetTime":"2026-08-29T02:00:00+08:00"}}],"usages":{"limit_5h":{"used_ratio":0.7,"reset_time":"2026-08-29T02:00:00+08:00"},"limit_month_total":{"used_ratio":0.2536,"reset_time":"2026-11-05T00:00:00Z"},"limit_month_code":{"used_ratio":0.9,"reset_time":"2026-11-05T00:00:00Z"}}}"""))
            {
                var newPlanParsed = UsageParser.Kimi(newShape.RootElement, now);
                check(newPlanParsed.Windows is [{ Label: "5-hour" }, { Label: "Monthly" }] && Math.Abs(newPlanParsed.Windows[0].UsedPercent - 70) < 0.001 &&
                    Math.Abs(newPlanParsed.Windows[1].UsedPercent - 25.36) < 0.01, "Current-shape response reads remaining counts and the account-level monthly total");
            }
            using (var invalid = JsonDocument.Parse("""{"limits":[{"detail":{"used":"-5","limit":"500"}}]}"""))
            {
                try { UsageParser.Kimi(invalid.RootElement, now); check(false, "Negative Kimi usage must not become a fabricated zero"); }
                catch (InvalidDataException) { check(true, "Negative Kimi usage must not become a fabricated zero"); }
            }
        }
        finally { File.Delete(path); File.Delete(path + ".lock"); File.Delete(path + ".tmp"); }
    }
    private sealed class FakeTransport : ILcdTransport
    {
        public List<byte[]> Writes { get; } = [];
        public int Flushes; public bool Disposed, FailWrite, Timeout; public byte Reply = 1; public int ReadSize = 6;
        public void Write(byte[] bytes) { if (FailWrite) throw new IOException("Simulated unplug"); Writes.Add(bytes.ToArray()); }
        public int Read(byte[] bytes) { if (Timeout) throw new TimeoutException(); int count = Math.Min(ReadSize, bytes.Length); Array.Fill(bytes, Reply, 0, count); return count; }
        public void Flush() => Flushes++;
        public void Dispose() => Disposed = true;
    }
}
