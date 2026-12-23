using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace CodexCockpit;

// A desktop launcher for users whose Windows configuration disallows event tasks.
internal static class JointLaunch
{
    private const string Description = "同时打开 Codex 和 Codex Cockpit 状态条";
    private const string Arguments = "--open-codex";
    private static readonly object Gate = new();

    internal static string CreateShortcut(string? directory = null)
    {
        directory ??= Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
            throw new IOException("找不到桌面目录。");
        var path = Path.Combine(directory, "Codex + Cockpit.lnk");
        var exe = Environment.ProcessPath ?? throw new IOException("找不到当前程序。");
        var workingDirectory = Path.GetDirectoryName(exe)!;

        lock (Gate)
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0
                    && Matches(path)) return path;
                throw new IOException("桌面上已有其他同名文件，未覆盖。");
            }
            // Publish without replacing any file created concurrently at the final path.
            var temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".lnk");
            try
            {
                WithShortcut(temp, link =>
                {
                    link.TargetPath = exe;
                    link.WorkingDirectory = workingDirectory;
                    link.Arguments = Arguments;
                    link.Description = Description;
                    link.Save();
                });
                if (!Matches(temp)) throw new IOException("无法确认桌面快捷方式已保存。");
                File.Move(temp, path);
                return path;
            }
            finally { File.Delete(temp); }
        }

        bool Matches(string file)
        {
            bool match = false;
            WithShortcut(file, link => match =
                string.Equals((string)link.TargetPath, exe, StringComparison.OrdinalIgnoreCase) &&
                string.Equals((string)link.WorkingDirectory, workingDirectory, StringComparison.OrdinalIgnoreCase) &&
                (string)link.Arguments == Arguments && (string)link.Description == Description);
            return match;
        }
    }

    private static void WithShortcut(string path, Action<dynamic> action)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        try
        {
            dynamic link = shell.CreateShortcut(path);
            try { action(link); }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    internal static void OpenCodex()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrEmpty(windows)) throw new IOException("找不到 Windows 目录。");
        var start = new ProcessStartInfo(Path.Combine(windows, "explorer.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { @"shell:AppsFolder\" + CodexLaunch.AppId }
        };
        using var explorer = Process.Start(start) ?? throw new IOException("无法打开 Codex。");
    }
}
