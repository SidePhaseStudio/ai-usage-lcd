using System.Text.Json;

namespace LcdPanelApp;

internal static class StartupTrace
{
    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CraigyBabyJ", "AiUsageLcd", "startup-attempt.json");

    internal static void Write(string status, Exception? error = null, string? path = null)
    {
        path ??= FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Environment.ProcessId + ".tmp";
        var entry = new
        {
            StartedAt = DateTimeOffset.Now,
            ProcessId = Environment.ProcessId,
            ExecutablePath = Environment.ProcessPath,
            Mode = "Windows sign-in task",
            Status = status,
            ErrorType = error?.GetType().Name,
            ErrorMessage = error?.Message
        };
        File.WriteAllText(temporary, JsonSerializer.Serialize(entry, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, true);
    }
}
