using System.Diagnostics;
using System.Text.Json;

namespace LcdPanelApp;

internal sealed record ClaudeOauthCredential(
    string AccessToken,
    string RefreshToken,
    string[] Scopes,
    string Plan,
    DateTimeOffset AccessTokenExpiresAt);

internal static class ClaudeCredentialRefresher
{
    internal static async Task<ClaudeOauthCredential> LoadAsync(string credentialPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(credentialPath))
            throw new UsageReadException("Sign in to Claude Code using /login with the same subscription as Desktop.", UsageFailureKind.Authentication);
        using var credentials = JsonDocument.Parse(await File.ReadAllTextAsync(credentialPath, cancellationToken));
        if (!credentials.RootElement.TryGetProperty("claudeAiOauth", out var oauth) ||
            !oauth.TryGetProperty("accessToken", out var access) || access.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(access.GetString()) ||
            !oauth.TryGetProperty("refreshToken", out var refresh) || refresh.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(refresh.GetString()) ||
            !oauth.TryGetProperty("scopes", out var scopesElement) || scopesElement.ValueKind != JsonValueKind.Array)
            throw new UsageReadException("Claude subscription login required in Claude Code.", UsageFailureKind.Authentication);

        string[] scopes = scopesElement.EnumerateArray()
            .Where(value => value.ValueKind == JsonValueKind.String)
            .Select(value => value.GetString()!)
            .Where(value => value.Length > 0)
            .ToArray();
        if (scopes.Length == 0)
            throw new UsageReadException("Claude login has no OAuth scopes; renew it once with claude auth login --claudeai.", UsageFailureKind.Authentication);
        long expiresAt = oauth.TryGetProperty("expiresAt", out var expiry) && expiry.TryGetInt64(out long milliseconds) ? milliseconds : 0;
        string plan = oauth.TryGetProperty("subscriptionType", out var subscription) && subscription.ValueKind == JsonValueKind.String ? subscription.GetString()! : "Subscription";
        return new(access.GetString()!, refresh.GetString()!, scopes, plan, DateTimeOffset.FromUnixTimeMilliseconds(expiresAt));
    }

    internal static bool NeedsRefresh(ClaudeOauthCredential credential, DateTimeOffset now) => credential.AccessTokenExpiresAt <= now.AddMinutes(5);

    // Claude Code owns the undocumented exchange and its refresh-token rotation.
    // We start a short real session and let the installed official client renew its own file.
    internal static async Task<ClaudeOauthCredential> RefreshAsync(string credentialPath, CancellationToken cancellationToken)
    {
        ClaudeOauthCredential before = await LoadAsync(credentialPath, cancellationToken);
        string? executable = FindClaudeExecutable();
        if (executable == null)
            throw new UsageReadException("Claude Code was not found. Use Set up / repair Claude to install or sign in.", UsageFailureKind.Authentication);
        try
        {
            using Process process = Process.Start(CreateRenewalProcess(executable, Path.GetDirectoryName(credentialPath)!))
                ?? throw new InvalidOperationException("Could not start Claude Code for automatic renewal.");
            try { await Task.Delay(TimeSpan.FromSeconds(20), cancellationToken); }
            finally
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                try { await process.WaitForExitAsync(CancellationToken.None); } catch (InvalidOperationException) { }
            }
            ClaudeOauthCredential after = await LoadAsync(credentialPath, cancellationToken);
            if (after.AccessToken == before.AccessToken || after.AccessTokenExpiresAt <= DateTimeOffset.UtcNow.AddMinutes(5))
                throw new UsageReadException("Claude Code did not renew its local login. Use Set up / repair Claude once.", UsageFailureKind.Authentication);
            return after;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (UsageReadException) { throw; }
        catch (Exception)
        {
            throw new UsageReadException("Claude Code could not renew its local login. Use Set up / repair Claude once.", UsageFailureKind.Authentication);
        }
    }

    internal static ProcessStartInfo CreateRenewalProcess(string executable, string workingDirectory) => new(executable)
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        WorkingDirectory = workingDirectory
    };

    internal static ProcessStartInfo CreateInteractiveLoginProcess(string executable) => new(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe")
    {
        UseShellExecute = true,
        Arguments = $"/k \"\"{executable}\" auth login --claudeai\""
    };

    internal static string? FindClaudeExecutable()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidates =
        [
            Path.Combine(appData, "npm", "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe"),
            Path.Combine(profile, ".local", "bin", "claude.exe")
        ];
        return candidates.FirstOrDefault(File.Exists);
    }
}
