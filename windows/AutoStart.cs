using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace GroovePaper;

/// <summary>随 Windows 登录自动启动。状态以注册表 Run 项为准，不写进 widget.json。</summary>
internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "GroovePaper";

    internal static string Command
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return (key?.GetValue(ValueName) as string ?? "").Trim();
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                return "";
            }
        }
    }

    internal static bool IsEnabled => Command.Length > 0;

    internal static bool PointsToCurrent =>
        string.Equals(Command, BuildCommand(), StringComparison.OrdinalIgnoreCase);

    internal static bool Enable()
    {
        var command = BuildCommand();
        if (command.Length == 0) return false;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null) return false;
            key.SetValue(ValueName, command);
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    internal static bool Disable()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    private static string BuildCommand()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) exe = Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrEmpty(exe)) return "";
        if (!string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
            return $"\"{exe}\"";
        // 通过 dotnet GroovePaper.dll 启动时，把入口 dll 一起写进命令行
        var entry = Environment.GetCommandLineArgs().FirstOrDefault() ?? "";
        return entry.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && File.Exists(entry)
            ? $"\"{exe}\" \"{entry}\""
            : "";
    }
}
