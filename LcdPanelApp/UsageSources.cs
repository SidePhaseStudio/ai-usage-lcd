using System.Diagnostics;
using System.Text.Json;

namespace LcdPanelApp;

public sealed record UsageWindow(string Label, double UsedPercent, DateTimeOffset? ResetsAt);
public enum UsageFailureKind { None, Authentication, RateLimited, Unavailable, WaitingForActivity }
public sealed class UsageReadException(string message, UsageFailureKind kind, DateTimeOffset? retryAt = null) : Exception(message)
{
    public UsageFailureKind Kind { get; } = kind;
    public DateTimeOffset? RetryAt { get; } = retryAt;
}
public sealed record UsageSnapshot(string Provider, string Plan, UsageWindow[] Windows, DateTimeOffset? UpdatedAt, string Status, bool IsError = false, UsageFailureKind Failure = UsageFailureKind.None, DateTimeOffset? RetryAt = null)
{
    public static UsageSnapshot Waiting(string name) => new(name, "Subscription", [], null, "Connecting...");
    public bool IsStale(DateTimeOffset now, int refreshSeconds) => IsError || UpdatedAt == null || now - UpdatedAt > TimeSpan.FromSeconds(Math.Max(300, refreshSeconds * 3));
    public UsageSnapshot Fail(string message, UsageFailureKind kind = UsageFailureKind.Unavailable, DateTimeOffset? retryAt = null) => this with { Status = message, IsError = true, Failure = kind, RetryAt = retryAt };
}

public static class UsageParser
{
    public static UsageSnapshot Codex(JsonElement root, DateTimeOffset now)
    {
        JsonElement limits = root.GetProperty("rateLimits");
        if (root.TryGetProperty("rateLimitsByLimitId", out var buckets) && buckets.ValueKind == JsonValueKind.Object && buckets.TryGetProperty("codex", out var standard)) limits = standard;
        var windows = new List<UsageWindow>();
        foreach (string key in new[] { "primary", "secondary" })
        {
            if (!limits.TryGetProperty(key, out var w) || w.ValueKind != JsonValueKind.Object) continue;
            if (!TryPercent(w, "usedPercent", out double used)) continue;
            int minutes = w.TryGetProperty("windowDurationMins", out var duration) && duration.TryGetInt32(out int d) ? d : 0;
            string label = minutes switch { 300 => "5-hour", 10080 => "Weekly", > 0 when minutes % 1440 == 0 => $"{minutes / 1440}-day", > 0 when minutes % 60 == 0 => $"{minutes / 60}-hour", > 0 => $"{minutes}-min", _ => key == "primary" ? "Primary" : "Secondary" };
            windows.Add(new(label, used, UnixTime(w, "resetsAt")));
        }
        if (windows.Count == 0) throw new InvalidDataException("Codex did not return subscription usage windows.");
        string plan = limits.TryGetProperty("planType", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : "Subscription";
        return new("Codex", plan, windows.ToArray(), now, "Live · Codex app server");
    }
    public static UsageSnapshot Claude(JsonElement root, string plan, DateTimeOffset now)
    {
        var windows = new List<UsageWindow>();
        foreach (var (key, label) in new[] { ("five_hour", "5-hour"), ("seven_day", "Weekly"), ("seven_day_sonnet", "Sonnet weekly"), ("seven_day_opus", "Opus weekly") })
        {
            if (!root.TryGetProperty(key, out var w) || w.ValueKind != JsonValueKind.Object || !TryPercent(w, "utilization", out double used)) continue;
            DateTimeOffset? reset = null;
            if (w.TryGetProperty("resets_at", out var t) && t.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(t.GetString(), out var parsed)) reset = parsed;
            windows.Add(new(label, used, reset));
        }
        if (windows.Count == 0) throw new InvalidDataException("Claude did not return subscription usage windows.");
        return new("Claude", plan, windows.ToArray(), now, "Claude subscription usage (undocumented endpoint)");
    }
    private static bool TryPercent(JsonElement element, string name, out double percent)
    {
        percent = 0;
        return element.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out percent) && double.IsFinite(percent) && percent >= 0 && percent <= 100;
    }
    private static DateTimeOffset? UnixTime(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetInt64(out var seconds)) return null;
        try { return DateTimeOffset.FromUnixTimeSeconds(seconds); } catch (ArgumentOutOfRangeException) { return null; }
    }
}

public interface IUsageReader { Task<UsageSnapshot> ReadAsync(CancellationToken cancellationToken); }

public sealed class CodexReader(AppSettings settings) : IUsageReader
{
    public static string? FindExecutable(string configured)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return File.Exists(configured) ? configured : null;
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string npm = Path.Combine(appData, "npm", "node_modules", "@openai", "codex", "node_modules", "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc");
        // Explorer's PATH can contain a Store execution alias which is not a launchable
        // app-server binary. Prefer the actual installed CLI over those shims.
        foreach (string folder in new[] { Path.Combine(npm, "bin"), Path.Combine(npm, "codex") }.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)))
        {
            try { string candidate = Path.Combine(folder.Trim('"'), "codex.exe"); if (File.Exists(candidate)) return candidate; } catch (ArgumentException) { }
        }
        return null;
    }
    public static ProcessStartInfo CreateInteractiveLoginProcess(string executable)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe")
        {
            UseShellExecute = true,
            Arguments = $"/k \"\"{executable}\" login\""
        };
        return start;
    }
    public async Task<UsageSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        string executable = FindExecutable(settings.CodexExecutable) ?? throw new InvalidOperationException("Codex CLI not found. Set CodexExecutable in settings.");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = AppSettings.DataDirectory };
        start.ArgumentList.Add("app-server");
        // No thread or turn is created. These three messages only read account metadata.
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Codex app server.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        var ct = timeout.Token;
        var stderr = DrainAsync(process.StandardError, ct);
        try
        {
            await SendAsync(process, new { id = 1, method = "initialize", @params = new { clientInfo = new { name = "ai_usage_lcd", title = "AI Usage LCD", version = "1.0.0" } } }, ct);
            await ReceiveAsync(process, 1, ct);
            await SendAsync(process, new { method = "initialized", @params = new { } }, ct);
            await SendAsync(process, new { id = 2, method = "account/rateLimits/read" }, ct);
            var result = await ReceiveAsync(process, 2, ct);
            return UsageParser.Codex(result, DateTimeOffset.UtcNow);
        }
        finally
        {
            try { process.StandardInput.Close(); if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            timeout.Cancel();
            try { await stderr; } catch (OperationCanceledException) { }
        }
    }
    private static async Task SendAsync(Process process, object message, CancellationToken ct)
    {
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), ct);
        await process.StandardInput.FlushAsync(ct);
    }
    private static async Task<JsonElement> ReceiveAsync(Process process, int id, CancellationToken ct)
    {
        while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
        {
            JsonDocument document;
            try { document = JsonDocument.Parse(line); } catch (JsonException) { continue; }
            using (document)
            {
                var root = document.RootElement;
                if (!root.TryGetProperty("id", out var responseId) || !responseId.TryGetInt32(out var number) || number != id) continue;
                if (root.TryGetProperty("error", out _)) throw new InvalidOperationException("Codex usage unavailable. Run codex login with ChatGPT.");
                return root.GetProperty("result").Clone();
            }
        }
        throw new IOException("Codex app server closed before returning usage.");
    }
    private static async Task DrainAsync(StreamReader stream, CancellationToken ct)
    {
        // Deliberately discard stderr: CLI diagnostics can contain personal account context.
        char[] buffer = new char[2048];
        while (await stream.ReadAsync(buffer.AsMemory(), ct) > 0) { }
    }
}
