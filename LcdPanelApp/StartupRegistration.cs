using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LcdPanelApp;

internal static class StartupRegistration
{
    internal const string ShortcutFileName = "AI Usage LCD.lnk";
    internal const string StartupArguments = "--tray --startup";
    private const string LegacyValueName = "CraigyBabyJ.AiUsageLcd";
    private const string LegacyKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    internal static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), ShortcutFileName);

    internal static bool IsEnabled() => File.Exists(ShortcutPath) || LegacyIsEnabled();

    internal static void MigrateLegacyIfEnabled()
    {
        if (!File.Exists(ShortcutPath) && LegacyIsEnabled()) Enable();
    }

    internal static void Enable()
    {
        string executablePath = Environment.ProcessPath ?? throw new InvalidOperationException("Windows could not determine the application path.");
        CreateShortcut(ShortcutPath, executablePath);

        // Remove the older Run entry only after its replacement is safely registered.
        using var key = Registry.CurrentUser.CreateSubKey(LegacyKeyPath);
        key.DeleteValue(LegacyValueName, false);
    }

    internal static void Disable()
    {
        File.Delete(ShortcutPath);
        using var key = Registry.CurrentUser.CreateSubKey(LegacyKeyPath);
        key.DeleteValue(LegacyValueName, false);
    }

    internal static void CreateShortcut(string shortcutPath, string executablePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath)!);
        string temporary = Path.Combine(Path.GetDirectoryName(shortcutPath)!, $"AI Usage LCD.{Environment.ProcessId}.tmp.lnk");
        object? shellObject = null;
        object? shortcutObject = null;
        try
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows shortcut support is unavailable.");
            shellObject = Activator.CreateInstance(shellType) ?? throw new InvalidOperationException("Windows shortcut support could not start.");
            dynamic shell = shellObject;
            shortcutObject = shell.CreateShortcut(temporary);
            dynamic shortcut = shortcutObject;
            shortcut.TargetPath = executablePath;
            shortcut.Arguments = StartupArguments;
            shortcut.WorkingDirectory = Path.GetDirectoryName(executablePath)!;
            shortcut.Description = "Start AI Usage LCD in the system tray";
            shortcut.IconLocation = executablePath + ",0";
            shortcut.WindowStyle = 7;
            shortcut.Save();
            File.Move(temporary, shortcutPath, true);
        }
        catch (Exception ex)
        {
            File.Delete(temporary);
            throw new InvalidOperationException("Windows could not create the sign-in shortcut.", ex);
        }
        finally
        {
            if (shortcutObject != null && Marshal.IsComObject(shortcutObject)) Marshal.FinalReleaseComObject(shortcutObject);
            if (shellObject != null && Marshal.IsComObject(shellObject)) Marshal.FinalReleaseComObject(shellObject);
        }
    }

    private static bool LegacyIsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(LegacyKeyPath);
        return key?.GetValue(LegacyValueName) != null;
    }
}
