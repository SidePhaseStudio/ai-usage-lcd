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
    private static readonly Color White = Color.FromArgb(240, 245, 250);
    public static Bitmap Render(UsageSnapshot codex, UsageSnapshot claude, DateTimeOffset now, int refreshSeconds, string orientation = "Portrait")
    {
        if (orientation == "Landscape") return RenderLandscape(codex, claude, now, refreshSeconds);
        var bitmap = new Bitmap(320, 480, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        Text(g, "AI USAGE", 16, 5, 28, White, true, 210);
        Text(g, now.ToString("HH:mm"), 230, 10, 22, Muted, false, 82);
        DrawCard(g, codex, 46, CodexColor, now, refreshSeconds);
        DrawCard(g, claude, 262, ClaudeColor, now, refreshSeconds);
        return bitmap;
    }
    public static Bitmap RenderLandscape(UsageSnapshot codex, UsageSnapshot claude, DateTimeOffset now, int refreshSeconds)
    {
        var bitmap = new Bitmap(480, 320, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        Text(g, "AI USAGE", 14, 3, 28, White, true, 300);
        Text(g, now.ToString("HH:mm"), 389, 8, 22, Muted, false, 80);
        DrawLandscapeCard(g, codex, 10, CodexColor, now, refreshSeconds);
        DrawLandscapeCard(g, claude, 245, ClaudeColor, now, refreshSeconds);
        return bitmap;
    }
    private static void DrawLandscapeCard(Graphics g, UsageSnapshot snapshot, int left, Color accent, DateTimeOffset now, int refreshSeconds)
    {
        using var background = new SolidBrush(Card);
        using var stripe = new SolidBrush(accent);
        g.FillRectangle(background, left, 43, 225, 269);
        g.FillRectangle(stripe, left, 43, 3, 269);
        int x = left + 12;
        Text(g, snapshot.Provider, x, 47, 28, White, true, 137);
        string plan = snapshot.Plan.Equals("Subscription", StringComparison.OrdinalIgnoreCase) ? "PLAN" : snapshot.Plan.ToUpperInvariant();
        Text(g, plan, left + 153, 55, 20, accent, true, 65);
        bool stale = snapshot.IsStale(now, refreshSeconds);
        for (int i = 0; i < Math.Min(2, snapshot.Windows.Length); i++)
        {
            var window = snapshot.Windows[i];
            int y = 89 + i * 122;
            Text(g, window.Label, x, y, 22, Muted, true, 108);
            Text(g, $"{window.UsedPercent:0.#}%", left + 122, y - 4, 28, stale ? Muted : White, true, 93);
            using var track = new SolidBrush(Color.FromArgb(46, 57, 72));
            using var fill = new SolidBrush(stale ? Muted : window.UsedPercent >= 90 ? Color.FromArgb(245, 109, 110) : accent);
            g.FillRectangle(track, x, y + 32, 201, 7);
            if (window.UsedPercent > 0) g.FillRectangle(fill, x, y + 32, (float)(201 * Math.Clamp(window.UsedPercent, 0, 100) / 100), 7);
            // Narrower cards: keep readable type and split reset countdown/date.
            string reset = ResetText(window.ResetsAt, now);
            string[] parts = reset.Split(" · ", 2);
            Text(g, parts[0], x, y + 43, 20, Muted, false, 204);
            if (parts.Length > 1) Text(g, parts[1], x, y + 66, 20, Muted, false, 204);
        }
        if (snapshot.Windows.Length == 0)
        {
            Text(g, snapshot.Failure == UsageFailureKind.WaitingForActivity ? "WAITING FOR DATA" : UnavailableHeading(snapshot), x, 100, 17, accent, true, 205);
            Text(g, "--", x, 136, 30, White, true, 200);
            Text(g, "See desktop for details", x, 180, 17, Muted, false, 204);
        }
        string? notice = snapshot.Failure == UsageFailureKind.Authentication ? "SIGN-IN REQUIRED" : snapshot.RetryAt is { } retry ? $"Retry {retry.ToLocalTime():HH:mm}" : stale ? snapshot.UpdatedAt is { } updated ? $"STALE · last {updated.ToLocalTime():HH:mm}" : "No reading yet" : null;
        // Keep warnings in the gap between the two blocks, clear of reset dates.
        if (notice != null) Text(g, notice, x, snapshot.Windows.Length >= 2 ? 183 : 283, 17, ClaudeColor, false, 204);
    }
    private static void DrawCard(Graphics g, UsageSnapshot snapshot, int top, Color accent, DateTimeOffset now, int refreshSeconds)
    {
        using var background = new SolidBrush(Card);
        g.FillRectangle(background, 12, top, 296, 210);
        using var stripe = new SolidBrush(accent);
        g.FillRectangle(stripe, 12, top, 3, 210);
        Text(g, snapshot.Provider, 26, top + 5, 28, White, true, 170);
        string plan = snapshot.Plan.Equals("Subscription", StringComparison.OrdinalIgnoreCase) ? "PLAN" : snapshot.Plan.ToUpperInvariant();
        Text(g, plan, 204, top + 10, 22, accent, true, 90);
        bool stale = snapshot.IsStale(now, refreshSeconds);
        if (snapshot.Windows.Length == 0)
        {
            Text(g, UnavailableHeading(snapshot), 26, top + 55, 18, accent, true, 264);
            Text(g, snapshot.IsError ? "--" : "...", 26, top + 75, 26, White, true, 264);
            Text(g, snapshot.Failure == UsageFailureKind.WaitingForActivity ? "Use Claude Code normally" : snapshot.Failure == UsageFailureKind.RateLimited ? "No sign-in needed" : snapshot.IsError ? "See desktop for details" : "Waiting for usage data", 26, top + 118, 20, Muted, false, 260);
        }
        else
        {
            for (int i = 0; i < Math.Min(2, snapshot.Windows.Length); i++) DrawWindow(g, snapshot.Windows[i], top + 44 + i * 64, accent, stale, now);
            if (snapshot.Windows.Length == 1) Text(g, "No second limit reported", 26, top + 114, 20, Muted, false, 264);
        }
        string? notice = snapshot.RetryAt is { } retryAt ? $"{(snapshot.UpdatedAt == null ? "Retry" : "STALE · retry")} {retryAt.ToLocalTime():HH:mm}" : snapshot.UpdatedAt == null ? (snapshot.IsError ? "UNAVAILABLE · no reading" : "Connecting securely...") : stale ? $"STALE · last {snapshot.UpdatedAt.Value.ToLocalTime():HH:mm}" : snapshot.Windows.Length > 2 ? $"+{snapshot.Windows.Length - 2} limits in desktop app" : null;
        if (snapshot.Failure == UsageFailureKind.Authentication) notice = "SIGN-IN REQUIRED";
        if (snapshot.Failure == UsageFailureKind.WaitingForActivity) notice = "Local feed · no reading";
        if (notice != null) Text(g, notice, 26, top + 180, 20, stale ? ClaudeColor : Muted, false, 266);
    }
    internal static string UnavailableHeading(UsageSnapshot snapshot) => !snapshot.IsError ? "READING USAGE" : snapshot.Failure switch
    {
        UsageFailureKind.Authentication => "SIGN-IN REQUIRED",
        UsageFailureKind.RateLimited => "RATE LIMITED",
        UsageFailureKind.WaitingForActivity => "WAITING FOR CLAUDE CODE",
        _ => "TEMPORARILY OFFLINE"
    };
    private static void DrawWindow(Graphics g, UsageWindow window, int y, Color accent, bool stale, DateTimeOffset now)
    {
        Text(g, window.Label, 26, y - 2, 22, Muted, true, 140);
        Text(g, $"{window.UsedPercent:0.#}% used", 168, y - 2, 22, stale ? Muted : White, true, 130);
        using var track = new SolidBrush(Color.FromArgb(46, 57, 72));
        g.FillRectangle(track, 26, y + 28, 266, 7);
        using var fill = new SolidBrush(stale ? Muted : window.UsedPercent >= 90 ? Color.FromArgb(245, 109, 110) : accent);
        if (window.UsedPercent > 0) g.FillRectangle(fill, 26, y + 28, (float)(266 * Math.Clamp(window.UsedPercent, 0, 100) / 100), 7);
        Text(g, ResetText(window.ResetsAt, now), 26, y + 38, 20, Muted, false, 267);
    }
    public static string ResetText(DateTimeOffset? reset, DateTimeOffset now)
    {
        if (reset == null) return "Reset time unavailable";
        var remaining = reset.Value - now;
        if (remaining <= TimeSpan.Zero) return "Reset due · awaiting data";
        string time = remaining.TotalDays >= 1 ? $"{(int)remaining.TotalDays}d {remaining.Hours}h" : remaining.TotalHours >= 1 ? $"{(int)remaining.TotalHours}h {remaining.Minutes}m" : $"{Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes))}m";
        return $"Reset {time} · {reset.Value.ToLocalTime():ddd HH:mm}";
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
