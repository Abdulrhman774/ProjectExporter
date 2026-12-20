using System.Diagnostics;
using Microsoft.Win32;

namespace ProjectExporter.Services;

/// <summary>
/// Manages per-user Windows Explorer right-click menu entries under HKCU\Software\Classes
/// (no Administrator privileges required).
/// </summary>
public static class ExplorerIntegrationService
{
    private const string MenuName = "ProjectExporter";
    private const string MenuLabel = "Export with ProjectExporter";

    private static readonly string[] TargetKeys =
    [
        @"Software\Classes\Directory\shell\" + MenuName,
        @"Software\Classes\Directory\Background\shell\" + MenuName,
        @"Software\Classes\*\shell\" + MenuName
    ];

    public static bool IsRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(TargetKeys[0]);
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    public static (bool Success, string Message) Register()
    {
        try
        {
            var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return (false, "Could not determine executable path.");
            }

            // Directory right-click -> "%1"
            WriteMenuKey(TargetKeys[0], exePath, $"\"{exePath}\" \"%1\"");
            // Directory background right-click -> "%V"
            WriteMenuKey(TargetKeys[1], exePath, $"\"{exePath}\" \"%V\"");
            // File right-click -> "%1"
            WriteMenuKey(TargetKeys[2], exePath, $"\"{exePath}\" \"%1\"");

            return (true, "Added \"Export with ProjectExporter\" to Windows Explorer context menu.");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to register Explorer menu: {ex.Message}");
        }
    }

    public static (bool Success, string Message) Unregister()
    {
        try
        {
            foreach (var keyPath in TargetKeys)
            {
                Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            }
            return (true, "Removed \"Export with ProjectExporter\" from Windows Explorer context menu.");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to remove Explorer menu: {ex.Message}");
        }
    }

    private static void WriteMenuKey(string keyPath, string exePath, string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        key.SetValue(string.Empty, MenuLabel);
        key.SetValue("Icon", $"\"{exePath}\",0");

        using var cmdKey = key.CreateSubKey("command");
        cmdKey.SetValue(string.Empty, command);
    }
}
