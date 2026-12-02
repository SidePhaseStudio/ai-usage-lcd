using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LcdPanelApp;

// Kimi membership reader; no prompts, browser access or token refresh.
// The usage endpoint is undocumented (same posture as the Claude subscription reader),
// so scheduling is persisted and rate limits back off exactly like Claude's.
// The API key is the user's own Kimi coding key: explicit setting, KIMI_API_KEY /
// KIMI_CODING_API_KEY, or the key the Kimi desktop app auto-provisions in
// %APPDATA%\kimi-desktop\daimon-share\config.toml. Only its SHA-256 fingerprint is cached.
public sealed class KimiUsageReader : IUsageReader
{
    private const int MinimumPollSeconds = 300;
    internal sealed record State(DateTimeOffset NotBefore, int Failures, string Revision, UsageSnapshot? Snapshot);
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(25) };
    private readonly AppSettings settings;
    private readonly string path;
    private readonly Func<CancellationToken, Task<UsageSnapshot>> fetch;
    private readonly Func<string> revision;
    private readonly Func<DateTimeOffset> clock;
    public KimiUsageReader(AppSettings settings) : this(settings,
        Path.Combine(AppSettings.DataDirectory, "kimi-cache.json"), ct => ReadLiveAsync(settings.KimiApiKey, ct),
        () => KeyRevision(settings.KimiApiKey), () => DateTimeOffset.UtcNow) { }
    internal KimiUsageReader(AppSettings settings, string path, Func<CancellationToken, Task<UsageSnapshot>> fetch, Func<string> revision, Func<DateTimeOffset> clock)
    { this.settings = settings; this.path = path; this.fetch = fetch; this.revision = revision; this.clock = clock; }

    public async Task<UsageSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var gate = await LockAsync(cancellationToken);
        var now = clock();
        string accountRevision = revision();
        State? saved = null;
        if (File.Exists(path))
        {
            try { saved = JsonSerializer.Deserialize<State>(await File.ReadAllTextAsync(path, cancellationToken)); }
            catch (JsonException) { File.Delete(path); }
        }
        if (saved != null && (saved.Failures is < 0 or > 5 || saved.Snapshot is { } s &&
            (s.Provider != "Kimi" || s.Windows == null || s.Windows.Any(w => w == null || !double.IsFinite(w.UsedPercent) || w.UsedPercent < 0 || w.UsedPercent > 100))))
            throw new InvalidDataException("Kimi local cache is invalid; no request sent.");
        UsageSnapshot? previous = saved?.Revision == accountRevision ? saved.Snapshot : null;
        if (saved?.NotBefore > now)
        {
            return previous ?? UsageSnapshot.Waiting("Kimi").Fail($"Next Kimi check after {saved.NotBefore.ToLocalTime():HH:mm}.", UsageFailureKind.Unavailable, saved.NotBefore);
        }
        int pollSeconds = Math.Max(MinimumPollSeconds, Math.Clamp(settings.RefreshSeconds, 60, 3600));
        var next = now.AddSeconds(pollSeconds);
        int failures = saved?.Failures ?? 0;
        Save(new(next, failures, accountRevision, previous));
        UsageSnapshot result;
        try
        {
            result = await fetch(cancellationToken);
            failures = 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            var kind = ex is UsageReadException typed ? typed.Kind : UsageFailureKind.Unavailable;
            string message = ex is UsageReadException or InvalidDataException ? ex.Message : "Kimi usage read failed; retrying later.";
            if (kind == UsageFailureKind.RateLimited)
            {
                failures = Math.Min(failures + 1, 5);
                next = now.AddSeconds(Math.Max(pollSeconds, Math.Min(3600, 300 * Math.Pow(2, failures - 1))));
            }
            if (ex is UsageReadException { RetryAt: { } providerRetry } && providerRetry > next) next = providerRetry;
            result = (previous ?? UsageSnapshot.Waiting("Kimi")).Fail(message, kind, next);
        }
        Save(new(next, failures, accountRevision, result));
        return result;
    }

    private void Save(State state)
    {
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state));
        File.Move(temporary, path, true);
    }
    private async Task<FileStream> LockAsync(CancellationToken cancellationToken)
    {
        for (int attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 200) { await Task.Delay(200, cancellationToken); }
        }
    }

    internal static string FindApiKey(string configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && configured.Trim().StartsWith("sk-", StringComparison.Ordinal)) return configured.Trim();
        foreach (string variable in new[] { "KIMI_API_KEY", "KIMI_CODING_API_KEY" })
        {
            string? value = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(value) && value.Trim().StartsWith("sk-", StringComparison.Ordinal)) return value.Trim();
        }
        try
        {
            string configPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "kimi-desktop", "daimon-share", "config.toml");
            if (File.Exists(configPath))
            {
                var match = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(configPath), """"api_key\s*=\s*"([^"]+)"""");
                if (match.Success && match.Groups[1].Value.StartsWith("sk-", StringComparison.Ordinal)) return match.Groups[1].Value;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return "";
    }
    internal static string KeyRevision(string configured)
    {
        string key = FindApiKey(configured);
        // Fingerprint only; the key itself is never written to the cache file.
        return key.Length == 0 ? "missing" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
    }
    internal static string UsageEndpointFromConfig(string config)
    {
        var match = System.Text.RegularExpressions.Regex.Match(config, "base_url\\s*=\\s*\"(https://[^\"\\s]+)\"");
        return match.Success ? match.Groups[1].Value.TrimEnd('/') + "/usages" : "https://api.kimi.com/coding/v1/usages";
    }
    internal static string FindUsageEndpoint()
    {
        try
        {
            string configPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "kimi-desktop", "daimon-share", "config.toml");
            if (File.Exists(configPath)) return UsageEndpointFromConfig(File.ReadAllText(configPath));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return "https://api.kimi.com/coding/v1/usages";
    }
    internal static async Task<UsageSnapshot> ReadLiveAsync(string configuredKey, CancellationToken cancellationToken)
    {
        string key = FindApiKey(configuredKey);
        if (key.Length == 0)
            throw new UsageReadException("No Kimi API key found. Sign in to the Kimi desktop app, or set KimiApiKey / KIMI_API_KEY.", UsageFailureKind.Authentication);
        using var request = new HttpRequestMessage(HttpMethod.Get, FindUsageEndpoint());
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.UserAgent.ParseAdd("AiUsageLcd/1.0");
        using var response = await Client.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new UsageReadException("Kimi rejected the API key. Open the Kimi app and sign in again.", UsageFailureKind.Authentication);
        if ((int)response.StatusCode == 429)
        {
            DateTimeOffset? retry = response.Headers.RetryAfter?.Date;
            if (response.Headers.RetryAfter?.Delta is { } delta) retry = DateTimeOffset.UtcNow.Add(delta);
            throw new UsageReadException("Kimi rate limited; no new sign-in needed.", UsageFailureKind.RateLimited, retry);
        }
        if (!response.IsSuccessStatusCode) throw new UsageReadException($"Kimi usage unavailable (HTTP {(int)response.StatusCode}).", UsageFailureKind.Unavailable);
        using var data = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return UsageParser.Kimi(data.RootElement, DateTimeOffset.UtcNow);
    }
}
