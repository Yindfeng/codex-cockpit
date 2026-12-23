using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace CodexCockpit;

internal static class JointLaunchTests
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("Cockpit launcher ");
        var path = Path.Combine(folder.FullName, "Codex + Cockpit.lnk");
        try
        {
            Check(JointLaunch.CreateShortcut(folder.FullName) == path && File.Exists(path), "desktop link");
            var bytes = File.ReadAllBytes(path);
            Check(JointLaunch.CreateShortcut(folder.FullName) == path && bytes.SequenceEqual(File.ReadAllBytes(path)),
                "repeated creation preserves the link");
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
            try
            {
                dynamic link = shell.CreateShortcut(path);
                try
                {
                    Check(string.Equals((string)link.TargetPath, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase),
                        "current executable");
                    Check(string.Equals((string)link.WorkingDirectory, Path.GetDirectoryName(Environment.ProcessPath),
                        StringComparison.OrdinalIgnoreCase), "working directory");
                    Check((string)link.Arguments == "--open-codex" && ((string)link.Description).Contains("Codex"),
                        "launch command and description");
                    link.Arguments = "--another-command";
                    link.Save();
                }
                finally { Marshal.FinalReleaseComObject(link); }
            }
            finally { Marshal.FinalReleaseComObject(shell); }
            bytes = File.ReadAllBytes(path);
            try { JointLaunch.CreateShortcut(folder.FullName); throw new Exception("Replaced unrelated desktop link"); }
            catch (IOException) { }
            Check(bytes.SequenceEqual(File.ReadAllBytes(path)), "foreign link unchanged");
            Console.WriteLine("OK  Optional joint launcher, repeated creation and name collision");
        }
        finally
        {
            File.Delete(path);
            folder.Delete();
        }
    }

    private static void Check(bool passed, string name)
    {
        if (!passed) throw new Exception("Joint launcher: " + name);
    }
}
