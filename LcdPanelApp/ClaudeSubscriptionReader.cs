using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace LcdPanelApp;

// Account-wide subscription reader; no prompts, browser access, token refresh or redirects.
// This endpoint is undocumented. Persist scheduling so diagnostics/restarts cannot hammer it.
public sealed class ClaudeSubscriptionReader : IUsageReader
{
    private const int MinimumSubscriptionPollSeconds = 300;
    internal sealed record State(DateTimeOffset NotBefore, int Failures, string Revision, UsageSnapshot? Snapshot);
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(25) };
    private readonly AppSettings settings;
    private readonly string path;
    private readonly Func<CancellationToken, Task<UsageSnapshot>> fetch;
    private readonly Func<string> revision;
    private readonly Func<DateTimeOffset> clock;
    public ClaudeSubscriptionReader(AppSettings settings) : this(settings,
        Path.Combine(AppSettings.DataDirectory, "claude-subscription-cache.json"), ReadLiveAsync,
        ClaudeStatusLineReader.CredentialRevision, () => DateTimeOffset.UtcNow) { }
    internal ClaudeSubscriptionReader(AppSettings settings, string path, Func<CancellationToken, Task<UsageSnapshot>> fetch, Func<string> revision, Func<DateTimeOffset> clock)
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
            (s.Provider != "Claude" || s.Windows == null || s.Windows.Any(w => w == null || !double.IsFinite(w.UsedPercent) || w.UsedPercent < 0 || w.UsedPercent > 100))))
            throw new InvalidDataException("Claude local cache is invalid; no request sent.");
        UsageSnapshot? previous = saved?.Revision == accountRevision ? saved.Snapshot : null;
        if (saved?.NotBefore > now)
        {
            return previous ?? UsageSnapshot.Waiting("Claude").Fail($"Next subscription check after {saved.NotBefore.ToLocalTime():HH:mm}.", UsageFailureKind.Unavailable, saved.NotBefore);
        }
        // Also honor cooldown files left by the previously deployed reader.
        string legacyCooldown = Path.Combine(Path.GetDirectoryName(path)!, "claude-cooldown.json");
        if (File.Exists(legacyCooldown))
        {
            using var legacy = JsonDocument.Parse(await File.ReadAllTextAsync(legacyCooldown, cancellationToken));
            if (legacy.RootElement.TryGetProperty("NotBefore", out var value) && value.TryGetDateTimeOffset(out var deadline) && deadline > now)
                return (previous ?? UsageSnapshot.Waiting("Claude")).Fail("Claude rate limited; respecting existing cooldown.", UsageFailureKind.RateLimited, deadline);
        }
        int pollSeconds = Math.Max(MinimumSubscriptionPollSeconds, Math.Clamp(settings.RefreshSeconds, 60, 3600));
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
            string message = ex is UsageReadException or InvalidDataException ? ex.Message : "Claude subscription read failed; retrying later.";
            if (kind == UsageFailureKind.RateLimited)
            {
                failures = Math.Min(failures + 1, 5);
                next = now.AddSeconds(Math.Max(pollSeconds, Math.Min(3600, 300 * Math.Pow(2, failures - 1))));
            }
            if (ex is UsageReadException { RetryAt: { } providerRetry } && providerRetry > next) next = providerRetry;
            result = (previous ?? UsageSnapshot.Waiting("Claude")).Fail(message, kind, next);
        }
        string endingRevision = revision();
        if (endingRevision != accountRevision)
        {
            // Claude Code can rotate its OAuth credentials while this read is in flight.
            // Keep the actual result (including a rate-limit response) and associate it
            // with the new revision. Replacing it with a generic login-change error hid
            // the actionable state and made the LCD claim it was temporarily offline.
            accountRevision = endingRevision;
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
    private static async Task<UsageSnapshot> ReadLiveAsync(CancellationToken cancellationToken)
    {
        string directory = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        string credentialPath = Path.Combine(directory, ".credentials.json");
        if (!File.Exists(credentialPath)) throw new UsageReadException("Sign in to Claude Code using /login with the same subscription as Desktop.", UsageFailureKind.Authentication);
        ClaudeOauthCredential credential = await ClaudeCredentialRefresher.LoadAsync(credentialPath, cancellationToken);
        bool renewed = false;
        if (ClaudeCredentialRefresher.NeedsRefresh(credential, DateTimeOffset.UtcNow))
        {
            credential = await ClaudeCredentialRefresher.RefreshAsync(credentialPath, cancellationToken);
            renewed = true;
        }
        HttpResponseMessage response = await SendUsageAsync(credential.AccessToken, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized && !renewed)
        {
            response.Dispose();
            credential = await ClaudeCredentialRefresher.RefreshAsync(credentialPath, cancellationToken);
            response = await SendUsageAsync(credential.AccessToken, cancellationToken);
        }
        using (response)
        {
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new UsageReadException("Claude sign-in was rejected after automatic renewal. Run claude auth login --claudeai once.", UsageFailureKind.Authentication);
        if ((int)response.StatusCode == 429)
        {
            DateTimeOffset? retry = response.Headers.RetryAfter?.Date;
            if (response.Headers.RetryAfter?.Delta is { } delta) retry = DateTimeOffset.UtcNow.Add(delta);
            throw new UsageReadException("Claude rate limited; no new sign-in needed.", UsageFailureKind.RateLimited, retry);
        }
        if (!response.IsSuccessStatusCode) throw new UsageReadException($"Claude subscription unavailable (HTTP {(int)response.StatusCode}).", UsageFailureKind.Unavailable);
        using var data = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return UsageParser.Claude(data.RootElement, credential.Plan, DateTimeOffset.UtcNow);
        }
    }

    private static async Task<HttpResponseMessage> SendUsageAsync(string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/api/oauth/usage");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Add("anthropic-beta", "oauth-2025-04-20");
        request.Headers.UserAgent.ParseAdd("AiUsageLcd/1.0");
        return await Client.SendAsync(request, cancellationToken);
    }
}
