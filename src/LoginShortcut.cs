using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CodexCockpit;

// A conventional per-user Windows Startup shortcut. No system-wide registration.
internal static class LoginShortcut
{
    private static string Link => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Codex Cockpit.lnk");
    internal static bool Enabled => File.Exists(Link);
    internal static void Set(bool enable, string? file = null)
    {
        string path = file ?? Link;
        if (!Path.IsPathFullyQualified(path)) throw new IOException("无法定位 Windows 启动目录。");
        string exe = Environment.ProcessPath ?? throw new IOException("找不到当前程序。");
        if (!enable && !File.Exists(path)) return;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        try
        {
            dynamic shortcut = shell.CreateShortcut(path);
            try
            {
                if (File.Exists(path) && !string.Equals(Path.GetFileName((string)shortcut.TargetPath),
                    Path.GetFileName(exe), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("启动目录中存在其他同名快捷方式，未修改。");
                if (!enable) { File.Delete(path); return; }
                shortcut.TargetPath = exe;
                shortcut.WorkingDirectory = Path.GetDirectoryName(exe);
                shortcut.Arguments = "--watch";
                shortcut.Description = "自动跟随 Codex 窗口显示会话状态条";
                shortcut.Save();
                if (!File.Exists(path)) throw new IOException("未创建快捷方式。");
            }
            finally { Marshal.FinalReleaseComObject(shortcut); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
}
