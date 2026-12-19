using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace LcdPanelApp;

public static class DashboardRenderer
{
    public static readonly Color Background = Color.FromArgb(13, 18, 25);
    public static readonly Color Card = Color.FromArgb(24, 32, 43);
    public static readonly Color Muted = Color.FromArgb(156, 171, 190);
    public static readonly Color CodexColor = Color.FromArgb(96, 216, 185);
    public static readonly Color ClaudeColor = Color.FromArgb(230, 166, 119);
    public static readonly Color KimiColor = Color.FromArgb(110, 168, 254);
    private static readonly Color White = Color.FromArgb(240, 245, 250);
    public static Bitmap Render(UsageSnapshot codex, UsageSnapshot claude, UsageSnapshot kimi, DateTimeOffset now, int refreshSeconds, string orientation = "Portrait")
    {
        if (orientation == "Landscape") return RenderLandscape(codex, claude, kimi, now, refreshSeconds);
        var bitmap = new Bitmap(320, 480, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        Text(g, "AI USAGE", 16, 5, 26, White, true, 200);
        Text(g, now.ToString("HH:mm"), 232, 9, 20, Muted, false, 80);
        DrawCard(g, codex, 40, CodexColor, now, refreshSeconds);
        DrawCard(g, claude, 186, ClaudeColor, now, refreshSeconds);
        DrawCard(g, kimi, 332, KimiColor, now, refreshSeconds);
        return bitmap;
    }
    public static Bitmap RenderLandscape(UsageSnapshot codex, UsageSnapshot claude, UsageSnapshot kimi, DateTimeOffset now, int refreshSeconds)
    {
        var bitmap = new Bitmap(480, 320, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        Text(g, "AI USAGE", 14, 3, 26, White, true, 300);
        Text(g, now.ToString("HH:mm"), 391, 8, 20, Muted, false, 78);
        DrawLandscapeCard(g, codex, 8, CodexColor, now, refreshSeconds);
        DrawLandscapeCard(g, claude, 165, ClaudeColor, now, refreshSeconds);
        DrawLandscapeCard(g, kimi, 322, KimiColor, now, refreshSeconds);
        return bitmap;
    }
    private static string PlanText(string plan)
    {
        if (plan.Equals("Subscription", StringComparison.OrdinalIgnoreCase)) return "PLAN";
        if (plan.StartsWith("LEVEL_", StringComparison.OrdinalIgnoreCase)) plan = plan[6..];
        return plan.ToUpperInvariant();
    }
    // Three cards share the 480px width, so each gets a single compact reset line.
    private static void DrawLandscapeCard(Graphics g, UsageSnapshot snapshot, int left, Color accent, DateTimeOffset now, int refreshSeconds)
    {
        using var background = new SolidBrush(Card);
        using var stripe = new SolidBrush(accent);
        g.FillRectangle(background, left, 43, 150, 269);
        g.FillRectangle(stripe, left, 43, 3, 269);
        int x = left + 10;
        Text(g, snapshot.Provider, x, 47, 22, White, true, 130);
        Text(g, PlanText(snapshot.Plan), x, 71, 15, accent, true, 130);
        bool stale = snapshot.IsStale(now, refreshSeconds);
        for (int i = 0; i < Math.Min(2, snapshot.Windows.Length); i++)
        {
            var window = snapshot.Windows[i];
            int y = 96 + i * 75;
            Text(g, window.Label, x, y, 17, Muted, true, 130);
            Text(g, $"{window.UsedPercent:0.#}%", x, y + 19, 26, stale ? Muted : White, true, 130);
            using var track = new SolidBrush(Color.FromArgb(46, 57, 72));
            using var fill = new SolidBrush(stale ? Muted : window.UsedPercent >= 90 ? Color.FromArgb(245, 109, 110) : accent);
            g.FillRectangle(track, x, y + 52, 130, 6);
            if (window.UsedPercent > 0) g.FillRectangle(fill, x, y + 52, (float)(130 * Math.Clamp(window.UsedPercent, 0, 100) / 100), 6);
            Text(g, CompactReset(window.ResetsAt, now), x, y + 62, 13, Muted, false, 130);
        }
        if (snapshot.Windows.Length == 0)
        {
            Text(g, snapshot.Failure == UsageFailureKind.WaitingForActivity ? "WAITING FOR DATA" : UnavailableHeading(snapshot), x, 100, 14, accent, true, 130);
            Text(g, "--", x, 122, 26, White, true, 130);
            Text(g, "See desktop for details", x, 160, 14, Muted, false, 130);
        }
        else if (snapshot.Windows.Length == 1)
        {
            Text(g, "No second limit reported", x, 192, 13, Muted, false, 130);
        }
        string? notice = snapshot.Failure == UsageFailureKind.Authentication ? "SIGN-IN REQUIRED" : snapshot.RetryAt is { } retry ? $"Retry {retry.ToLocalTime():HH:mm}" : stale ? snapshot.UpdatedAt is { } updated ? $"STALE · last {updated.ToLocalTime():HH:mm}" : "No reading yet" : null;
        if (snapshot.ApiStatus is { } apiStatus)
            Text(g, apiStatus, x, 255, 13, ClaudeColor, true, 140);
        else if (notice == null && snapshot.ApiSpend is { } today)
        {
            Text(g, $"API TODAY {today}", x, 249, 14, accent, true, 140);
            if (snapshot.ApiSpendMonth is { } month) Text(g, $"API MONTH {month}", x, 267, 14, accent, true, 140);
        }
        // Warnings sit between the windows and the credits balance at the card bottom.
        if (notice != null) Text(g, notice, x, 271, 12, ClaudeColor, false, 130);
        if (snapshot.ApiSpend == null && snapshot.Credits is { } credits) Text(g, $"Credits {credits}", x, 285, 15, accent, true, 140);
    }
    private static void DrawCard(Graphics g, UsageSnapshot snapshot, int top, Color accent, DateTimeOffset now, int refreshSeconds)
    {
        using var background = new SolidBrush(Card);
        g.FillRectangle(background, 12, top, 296, 140);
        using var stripe = new SolidBrush(accent);
        g.FillRectangle(stripe, 12, top, 3, 140);
        Text(g, snapshot.Provider, 26, top + 4, 21, White, true, 140);
        Text(g, PlanText(snapshot.Plan), 204, top + 8, 15, accent, true, 90);
        bool stale = snapshot.IsStale(now, refreshSeconds);
        if (snapshot.Windows.Length == 0)
        {
            Text(g, UnavailableHeading(snapshot), 26, top + 36, 15, accent, true, 264);
            Text(g, snapshot.IsError ? "--" : "...", 26, top + 54, 24, White, true, 264);
            Text(g, snapshot.Failure == UsageFailureKind.WaitingForActivity ? "Use Claude Code normally" : snapshot.Failure == UsageFailureKind.RateLimited ? "No sign-in needed" : snapshot.IsError ? "See desktop for details" : "Waiting for usage data", 26, top + 92, 14, Muted, false, 260);
        }
        else
        {
            // Stacked cards show the two windows side by side in half-width columns.
            for (int i = 0; i < Math.Min(2, snapshot.Windows.Length); i++) DrawWindowColumn(g, snapshot.Windows[i], 26 + i * 148, top + 34, 136, accent, stale, now);
            if (snapshot.Windows.Length == 1) Text(g, "No second limit reported", 174, top + 60, 14, Muted, false, 116);
        }
        string? notice = snapshot.RetryAt is { } retryAt ? $"{(snapshot.UpdatedAt == null ? "Retry" : "STALE · retry")} {retryAt.ToLocalTime():HH:mm}" : snapshot.UpdatedAt == null ? (snapshot.IsError ? "UNAVAILABLE · no reading" : "Connecting securely...") : stale ? $"STALE · last {snapshot.UpdatedAt.Value.ToLocalTime():HH:mm}" : snapshot.Windows.Length > 2 ? $"+{snapshot.Windows.Length - 2} limits in desktop app" : null;
        if (snapshot.Failure == UsageFailureKind.Authentication) notice = "SIGN-IN REQUIRED";
        if (snapshot.Failure == UsageFailureKind.WaitingForActivity) notice = "Local feed · no reading";
        if (notice == null && snapshot.ApiStatus is { } apiStatus)
            Text(g, apiStatus, 26, top + 103, 13, ClaudeColor, true, 266);
        else if (notice == null && snapshot.ApiSpend is { } today)
        {
            Text(g, $"API TODAY {today}", 26, top + 97, 14, accent, true, 266);
            if (snapshot.ApiSpendMonth is { } month) Text(g, $"API MONTH {month}", 26, top + 113, 14, accent, true, 266);
        }
        // Warnings sit above the purchased-credits balance at the card bottom.
        if (notice != null) Text(g, notice, 26, top + 103, 12, stale ? ClaudeColor : Muted, false, 266);
        if (snapshot.ApiSpend == null && snapshot.Credits is { } balance) Text(g, $"Credits {balance}", 26, top + 118, 14, accent, true, 266);
    }
    private static void DrawWindowColumn(Graphics g, UsageWindow window, int x, int y, int width, Color accent, bool stale, DateTimeOffset now)
    {
        Text(g, window.Label, x, y, 15, Muted, true, width);
        Text(g, $"{window.UsedPercent:0.#}%", x, y + 17, 22, stale ? Muted : White, true, width);
        using var track = new SolidBrush(Color.FromArgb(46, 57, 72));
        g.FillRectangle(track, x, y + 45, width, 5);
        using var fill = new SolidBrush(stale ? Muted : window.UsedPercent >= 90 ? Color.FromArgb(245, 109, 110) : accent);
        if (window.UsedPercent > 0) g.FillRectangle(fill, x, y + 45, (float)(width * Math.Clamp(window.UsedPercent, 0, 100) / 100), 5);
        Text(g, CompactReset(window.ResetsAt, now), x, y + 50, 13, Muted, false, width);
    }
    internal static string UnavailableHeading(UsageSnapshot snapshot) => !snapshot.IsError ? "READING USAGE" : snapshot.Failure switch
    {
        UsageFailureKind.Authentication => "SIGN-IN REQUIRED",
        UsageFailureKind.RateLimited => "RATE LIMITED",
        UsageFailureKind.WaitingForActivity => "WAITING FOR CLAUDE CODE",
        _ => "TEMPORARILY OFFLINE"
    };
    public static string ResetText(DateTimeOffset? reset, DateTimeOffset now)
    {
        if (reset == null) return "Reset time unavailable";
        var remaining = reset.Value - now;
        if (remaining <= TimeSpan.Zero) return "Reset due · awaiting data";
        string time = remaining.TotalDays >= 1 ? $"{(int)remaining.TotalDays}d {remaining.Hours}h" : remaining.TotalHours >= 1 ? $"{(int)remaining.TotalHours}h {remaining.Minutes}m" : $"{Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes))}m";
        return $"Reset {time} · {reset.Value.ToLocalTime():ddd HH:mm}";
    }
    // Narrow three-card columns cannot fit the full "Reset …" wording on one line.
    internal static string CompactReset(DateTimeOffset? reset, DateTimeOffset now)
    {
        if (reset == null) return "No reset time";
        var remaining = reset.Value - now;
        if (remaining <= TimeSpan.Zero) return "Reset due · awaiting data";
        string time = remaining.TotalDays >= 1 ? $"{(int)remaining.TotalDays}d {remaining.Hours}h" : remaining.TotalHours >= 1 ? $"{(int)remaining.TotalHours}h {remaining.Minutes}m" : $"{Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes))}m";
        return $"{time} · {reset.Value.ToLocalTime():ddd HH:mm}";
    }
    private static void Text(Graphics g, string text, float x, float y, float size, Color color, bool bold, float width)
    {
        using var font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(text, font, brush, new RectangleF(x, y, width, size * 1.7f), format);
    }
    public static byte[] ToPanelRgb565(Bitmap bitmap)
    {
        if (bitmap.Width == 320 && bitmap.Height == 480) return ToRgb565(bitmap);
        if (bitmap.Width != 480 || bitmap.Height != 320) throw new ArgumentException("LCD image must be 320x480 or 480x320.");
        // Preserve the upright desktop preview. Only the physical wire frame rotates.
        using var rotated = (Bitmap)bitmap.Clone();
        rotated.RotateFlip(RotateFlipType.Rotate270FlipNone);
        return ToRgb565(rotated);
    }
    public static byte[] ToRgb565(Bitmap bitmap)
    {
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] bgra = new byte[bitmap.Width * bitmap.Height * 4];
            for (int y = 0; y < bitmap.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, bgra, y * bitmap.Width * 4, bitmap.Width * 4);
            return LcdProtocol.ConvertToRgb565Le(bgra, bitmap.Width, bitmap.Height);
        }
        finally { bitmap.UnlockBits(data); }
    }
}
