using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;

namespace LcdPanelApp;

public sealed record UsageWindow(string Label, double UsedPercent, DateTimeOffset? ResetsAt);
public enum UsageFailureKind { None, Authentication, RateLimited, Unavailable, WaitingForActivity }
public sealed class UsageReadException(string message, UsageFailureKind kind, DateTimeOffset? retryAt = null) : Exception(message)
{
    public UsageFailureKind Kind { get; } = kind;
    public DateTimeOffset? RetryAt { get; } = retryAt;
}
public sealed record UsageSnapshot(string Provider, string Plan, UsageWindow[] Windows, DateTimeOffset? UpdatedAt, string Status, bool IsError = false, UsageFailureKind Failure = UsageFailureKind.None, DateTimeOffset? RetryAt = null, string? Credits = null, string? ApiSpend = null, string? ApiSpendMonth = null, string? ApiStatus = null)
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
        return new("Codex", plan, windows.ToArray(), now, "Live · Codex app server", Credits: CodexCredits(limits));
    }
    // Purchased top-up credits reported beside the subscription windows; absent for accounts without credits.
    // The balance is a credit count (usage is metered in credits per token), not a dollar amount, so no symbol.
    private static string? CodexCredits(JsonElement limits)
    {
        if (!limits.TryGetProperty("credits", out var credits) || credits.ValueKind != JsonValueKind.Object) return null;
        if (credits.TryGetProperty("unlimited", out var unlimited) && unlimited.ValueKind == JsonValueKind.True) return "Unlimited";
        if (!credits.TryGetProperty("hasCredits", out var has) || has.ValueKind != JsonValueKind.True) return null;
        if (!credits.TryGetProperty("balance", out var balance) || balance.ValueKind != JsonValueKind.String ||
            !double.TryParse(balance.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value)) return null;
        return value.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture);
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
        return new("Claude", plan, windows.ToArray(), now, "Claude subscription usage (undocumented endpoint)", Credits: ClaudeCredits(root));
    }
    // Paid-plan top-up ("extra usage"/usage credits) balance: monthly limit minus consumed credits.
    // May read negative when the provider lets spend run past the limit; reported as-is, never clamped to zero.
    // An extra_usage block flagged is_enabled:false means top-ups are not active on the account — there is no
    // balance worth showing, so the card omits the credits line rather than displaying a permanent zero.
    private static string? ClaudeCredits(JsonElement root)
    {
        if (!root.TryGetProperty("extra_usage", out var extra) || extra.ValueKind != JsonValueKind.Object ||
            !extra.TryGetProperty("monthly_limit", out var limit) || limit.ValueKind != JsonValueKind.Number || !limit.TryGetDouble(out double monthlyLimit)) return null;
        if (extra.TryGetProperty("is_enabled", out var en) && en.ValueKind == JsonValueKind.False) return null;
        double used = extra.TryGetProperty("used_credits", out var usedElement) && usedElement.ValueKind == JsonValueKind.Number && usedElement.TryGetDouble(out double u) ? u : 0;
        string currency = extra.TryGetProperty("currency", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "";
        int decimals = extra.TryGetProperty("decimal_places", out var dp) && dp.TryGetInt32(out int places) ? Math.Clamp(places, 0, 2) : 2;
        string symbol = currency.ToUpperInvariant() switch { "GBP" => "£", "USD" => "$", "EUR" => "€", "JPY" => "¥", "" => "", _ => currency + " " };
        return symbol + (monthlyLimit - used).ToString("N" + decimals, System.Globalization.CultureInfo.InvariantCulture);
    }
    public static UsageSnapshot Kimi(JsonElement root, DateTimeOffset now)
    {
        var windows = new List<UsageWindow>();
        // Rolling 5-hour rate window; prefer the entry reported as 300 minutes, else the first limit.
        // Current API shape reports remaining/limit counts in "limits"; older feeds reported used/limit.
        if (root.TryGetProperty("limits", out var limits) && limits.ValueKind == JsonValueKind.Array)
        {
            JsonElement? chosen = null;
            foreach (JsonElement candidate in limits.EnumerateArray())
            {
                if (candidate.ValueKind != JsonValueKind.Object) continue;
                if (candidate.TryGetProperty("window", out var window) &&
                    window.TryGetProperty("duration", out var duration) && duration.TryGetInt32(out int minutes) && minutes == 300 &&
                    window.TryGetProperty("timeUnit", out var unit) && unit.ValueKind == JsonValueKind.String && unit.GetString() == "TIME_UNIT_MINUTE")
                { chosen = candidate; break; }
                chosen ??= candidate;
            }
            if (chosen is { } rateWindow && rateWindow.TryGetProperty("detail", out var detail))
            {
                if (TryRatio(detail, "used", "limit", out double used))
                    windows.Add(new("5-hour", used, IsoTime(detail, "resetTime")));
                else if (TryCount(detail, "limit", out long limit) && TryCount(detail, "remaining", out long remaining) && limit > 0)
                {
                    double percent = (limit - remaining) / (double)limit * 100;
                    if (double.IsFinite(percent) && percent >= 0)
                        windows.Add(new("5-hour", Math.Clamp(percent, 0, 100), IsoTime(detail, "resetTime")));
                }
            }
        }
        // Older API / legacy plans: weekly strings under "usage".
        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
            TryRatio(usage, "used", "limit", out double weekly))
            windows.Add(new("Weekly", weekly, IsoTime(usage, "resetTime")));
        // Newer API: 0..1 used_ratio objects under "usages". Desktop/app usage counts against
        // the account-level monthly total; the code-only pool is a fallback for accounts that
        // report it alone.
        if (root.TryGetProperty("usages", out var usages) && usages.ValueKind == JsonValueKind.Object)
        {
            if (windows.Count == 0 && usages.TryGetProperty("limit_5h", out var five) && TryRatio(five, "used_ratio", out double fiveHour))
                windows.Add(new("5-hour", fiveHour, IsoTime(five, "reset_time")));
            if (usages.TryGetProperty("limit_month_total", out var total) && TryRatio(total, "used_ratio", out double monthly))
                windows.Add(new("Monthly", monthly, IsoTime(total, "reset_time")));
            else if (usages.TryGetProperty("limit_month_code", out var month) && TryRatio(month, "used_ratio", out double codeMonthly))
                windows.Add(new("Monthly", codeMonthly, IsoTime(month, "reset_time")));
        }
        // Kimi Desktop's agent gateway currently reports one account-wide quota
        // as totalQuota instead of the rolling-window shapes above.
        if (windows.Count == 0 && root.TryGetProperty("totalQuota", out var totalQuota) &&
            TryCount(totalQuota, "limit", out long totalLimit) && TryCount(totalQuota, "remaining", out long totalRemaining) && totalLimit > 0)
        {
            double percent = (totalLimit - totalRemaining) / (double)totalLimit * 100;
            if (double.IsFinite(percent) && percent >= 0)
                windows.Add(new("Quota", Math.Clamp(percent, 0, 100), IsoTime(totalQuota, "resetTime")));
        }
        if (windows.Count == 0) throw new InvalidDataException("Kimi did not return any usage windows.");
        string plan = root.TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object &&
            user.TryGetProperty("membership", out var membership) && membership.TryGetProperty("level", out var level) &&
            level.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(level.GetString())
            ? level.GetString()!.Trim() : "Subscription";
        return new("Kimi", plan, windows.ToArray(), now, "Kimi membership usage (undocumented endpoint)");
    }
    // Kimi returns 0..1 used_ratio fractions (as numbers or strings); values above 1 are
    // bursts past a soft limit and are clamped instead of discarding the reading.
    private static bool TryRatio(JsonElement element, string name, out double percent)
    {
        percent = 0;
        if (!element.TryGetProperty(name, out var value)) return false;
        double fraction;
        if (value.ValueKind == JsonValueKind.Number) { if (!value.TryGetDouble(out fraction)) return false; }
        else if (value.ValueKind == JsonValueKind.String) { if (!double.TryParse(value.GetString(), out fraction)) return false; }
        else return false;
        if (!double.IsFinite(fraction) || fraction < 0) return false;
        percent = Math.Clamp(fraction * 100, 0, 100);
        return true;
    }
    // Kimi returns counts as strings and allows bursting past a soft limit;
    // ratios above 100% are clamped instead of discarding the whole reading.
    private static bool TryRatio(JsonElement element, string usedName, string limitName, out double percent)
    {
        percent = 0;
        if (!TryCount(element, usedName, out long used) || !TryCount(element, limitName, out long limit) || limit <= 0) return false;
        percent = used / (double)limit * 100;
        if (!double.IsFinite(percent) || percent < 0) return false;
        percent = Math.Clamp(percent, 0, 100);
        return true;
    }
    private static bool TryCount(JsonElement element, string name, out long count)
    {
        count = 0;
        if (!element.TryGetProperty(name, out var value)) return false;
        if (value.ValueKind == JsonValueKind.Number) return value.TryGetInt64(out count);
        if (value.ValueKind == JsonValueKind.String) return long.TryParse(value.GetString(), out count);
        return false;
    }
    private static DateTimeOffset? IsoTime(JsonElement element, string name)
    {
        if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(value.GetString(), out var parsed)) return parsed;
        return null;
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

internal static class OpenAiApiCosts
{
    internal sealed record Summary(string Today, string Month);
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static DateTimeOffset notBefore;
    private static Summary? cached;

    internal static void ForgetCache() { cached = null; notBefore = default; }
    internal static async Task<(Summary? Costs, string? Status)> CurrentAsync(string? configuredKey, CancellationToken cancellationToken)
    {
        string? key = string.IsNullOrWhiteSpace(configuredKey) ? Environment.GetEnvironmentVariable("OPENAI_ADMIN_KEY") : configuredKey;
        if (string.IsNullOrWhiteSpace(key)) return (null, null);
        if (notBefore > DateTimeOffset.UtcNow) return (cached, cached == null ? "API COSTS UNAVAILABLE" : null);
        try
        {
            DateTime monthStart = new(DateTime.Today.Year, DateTime.Today.Month, 1);
            var localMonthStart = new DateTimeOffset(monthStart, TimeZoneInfo.Local.GetUtcOffset(monthStart)).ToUniversalTime();
            string url = $"https://api.openai.com/v1/organization/costs?start_time={localMonthStart.ToUnixTimeSeconds()}&end_time={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}&bucket_width=1d";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await Client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                notBefore = DateTimeOffset.UtcNow.AddMinutes(5);
                return (null, response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden ? "API KEY REJECTED" : response.StatusCode == System.Net.HttpStatusCode.TooManyRequests ? "API COSTS RATE LIMITED" : "API COSTS UNAVAILABLE");
            }
            using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
            cached = ParseSummary(document.RootElement, DateTimeOffset.Now);
            notBefore = DateTimeOffset.UtcNow.AddMinutes(5);
            return (cached, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch
        {
            notBefore = DateTimeOffset.UtcNow.AddMinutes(5);
            return (null, "API COSTS UNAVAILABLE");
        }
    }

    internal static Summary? ParseSummary(JsonElement root, DateTimeOffset now)
    {
        if (!root.TryGetProperty("data", out var buckets) || buckets.ValueKind != JsonValueKind.Array) return null;
        double today = 0, month = 0; string currency = "USD";
        foreach (JsonElement bucket in buckets.EnumerateArray())
        {
            if (!bucket.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) continue;
            bool isToday = bucket.TryGetProperty("start_time", out var start) && start.TryGetInt64(out long seconds) && DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime().Date == now.LocalDateTime.Date;
            foreach (JsonElement result in results.EnumerateArray())
            {
                if (!result.TryGetProperty("amount", out var amount) || amount.ValueKind != JsonValueKind.Object ||
                    !amount.TryGetProperty("value", out var value) || !value.TryGetDouble(out double cost) || !double.IsFinite(cost)) continue;
                month += cost;
                if (isToday) today += cost;
                if (amount.TryGetProperty("currency", out var code) && code.ValueKind == JsonValueKind.String) currency = code.GetString() ?? currency;
            }
        }
        string prefix = currency.Equals("USD", StringComparison.OrdinalIgnoreCase) ? "$" : currency.ToUpperInvariant() + " ";
        return new(prefix + today.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), prefix + month.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
    }
}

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
            var snapshot = UsageParser.Codex(result, DateTimeOffset.UtcNow);
            var api = await OpenAiApiCosts.CurrentAsync(settings.GetOpenAiAdminKey(), ct);
            return snapshot with { ApiSpend = api.Costs?.Today, ApiSpendMonth = api.Costs?.Month, ApiStatus = api.Status };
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
