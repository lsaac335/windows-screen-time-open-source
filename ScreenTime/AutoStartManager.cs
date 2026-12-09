using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace ScreenTime;

internal static class AutoStartManager
{
    public enum RegistrationState { Disabled, EnabledCurrentPath, EnabledOtherPath }

    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Entry = "ScreenTime.Local";

    public static bool IsEnabled => GetState() == RegistrationState.EnabledCurrentPath;

    public static RegistrationState GetState()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath, false);
            return ClassifyCommand(key?.GetValue(Entry) as string, Command);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return RegistrationState.Disabled;
        }
    }

    internal static RegistrationState ClassifyCommand(string? registeredValue, string expectedCommand)
    {
        if (string.IsNullOrWhiteSpace(registeredValue)) return RegistrationState.Disabled;
        return string.Equals(registeredValue.Trim(), expectedCommand.Trim(), StringComparison.OrdinalIgnoreCase)
            ? RegistrationState.EnabledCurrentPath
            : RegistrationState.EnabledOtherPath;
    }

    private static string Command => "\"" + Environment.ProcessPath + "\" --tray";

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, true);
        if (enabled)
        {
            key.SetValue(Entry, Command, RegistryValueKind.String);
            AppLogger.Info("AutoStart", "Enabled auto-start for current executable.");
        }
        else if (key.GetValue(Entry) != null)
        {
            // Clean up both matching and stale moved-folder ScreenTime.Local entries.
            key.DeleteValue(Entry, false);
            AppLogger.Info("AutoStart", "Removed auto-start entry.");
        }
    }
}
