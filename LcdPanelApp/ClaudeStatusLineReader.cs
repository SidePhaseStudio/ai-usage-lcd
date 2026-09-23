using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LcdPanelApp;

// No HTTP client; credential contents are never opened.
public sealed class ClaudeStatusLineReader : IUsageReader
{
    internal sealed record Feed(int SchemaVersion, DateTimeOffset CapturedAt, string CredentialRevision, UsageWindow[] Windows);
    private readonly string path;
    private readonly Func<string> revision;
    private readonly Func<DateTimeOffset> clock;
    public ClaudeStatusLineReader(AppSettings settings) : this(
        string.IsNullOrWhiteSpace(settings.ClaudeStatusLinePath) ? Path.Combine(AppSettings.DataDirectory, "claude-statusline.json") : settings.ClaudeStatusLinePath,
        CredentialRevision, () => DateTimeOffset.UtcNow) { }
    internal ClaudeStatusLineReader(string path, Func<string> revision, Func<DateTimeOffset> clock)
    { this.path = path; this.revision = revision; this.clock = clock; }

    internal static string CredentialRevision()
    {
        string directory = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        var file = new FileInfo(Path.Combine(directory, ".credentials.json"));
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file.FullName.ToUpperInvariant())));
        return file.Exists ? $"{hash}:{new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds()}:{file.Length}" : $"{hash}:missing";
    }

    internal static UsageSnapshot Waiting(string detail) => UsageSnapshot.Waiting("Claude").Fail(detail, UsageFailureKind.WaitingForActivity);

    public async Task<UsageSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return Waiting("Waiting for Claude Code status-line data. Use Claude Code normally; no extra login is requested by this app.");
        try
        {
            if (new FileInfo(path).Length > 16384) throw new InvalidDataException();
            var feed = JsonSerializer.Deserialize<Feed>(await File.ReadAllTextAsync(path, cancellationToken));
            var now = clock();
            if (feed == null || feed.SchemaVersion != 1 || feed.Windows == null || feed.CapturedAt == default || feed.CapturedAt > now.AddMinutes(1) ||
                feed.Windows.Length > 2 || feed.Windows.Any(w => w == null || w.Label is not ("5-hour" or "Weekly") || !double.IsFinite(w.UsedPercent) || w.UsedPercent < 0 || w.UsedPercent > 100 || w.ResetsAt == null) ||
                feed.Windows.Select(w => w.Label).Distinct().Count() != feed.Windows.Length) throw new InvalidDataException();
            if (feed.CredentialRevision != revision()) return Waiting("Claude login metadata changed. Waiting for fresh Claude Code status-line data.");
            var windows = feed.Windows.Where(w => w.ResetsAt > now).OrderBy(w => w.Label == "5-hour" ? 0 : 1).ToArray();
            if (windows.Length == 0) return Waiting("No current quota windows in the Claude Code feed. Waiting for session activity.");
            return new("Claude", "Subscription", windows, feed.CapturedAt, "Local Claude Code feed · last changed values; not a live subscription query");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { return Waiting("Claude status-line file unavailable or invalid. Waiting for a valid local feed."); }
    }
}
