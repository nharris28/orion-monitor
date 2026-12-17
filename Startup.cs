using Microsoft.Win32;

namespace HwMonitor;

/// <summary>
/// The "Run at startup" option: adds or removes an HKCU Run-key entry pointing at
/// the running executable. HKCU needs no admin rights to write; because the app's
/// manifest requires elevation, Windows shows a UAC prompt when it launches at
/// logon. The registry (not settings.json) is the single source of truth for this
/// preference, so the toggle always reflects what Windows will actually do.
/// </summary>
internal static class StartupEntry
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Orion Monitor";

    /// <summary>True when a startup entry for this app exists in the registry.</summary>
    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(ValueName) != null;
        }
        catch { return false; }
    }

    /// <summary>
    /// Adds (enabled) or removes (disabled) the startup entry and returns the resulting
    /// real state, so the UI button can reflect reality even if the write failed.
    /// </summary>
    public static bool Apply(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key == null) return IsEnabled();
            if (enabled)
            {
                string exe = Environment.ProcessPath ?? string.Empty;
                if (exe.Length == 0) return IsEnabled();
                key.SetValue(ValueName, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch { /* best effort -- the UI re-reads the real state either way */ }
        return IsEnabled();
    }
}