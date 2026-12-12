using System;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Xml.Linq;

namespace CodexCockpit;

/// <summary>Opt-in MSIX activation trigger. No logon task or always-on watcher.</summary>
internal static class CodexLaunch
{
    internal const string AppId = "OpenAI.Codex_2p2nqsd0c76g0!App";
    internal const string Argument = "--on-codex-open";
    internal const string Channel = "Microsoft-Windows-TWinUI/Operational";
    private const string Source = "https://github.com/Yindfeng/codex-cockpit";
    private const int Interactive = 3, ValidateOnly = 1, Create = 2, Update = 4;
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    internal static string UserSid
    {
        get
        {
            using var user = WindowsIdentity.GetCurrent();
            return user.User?.Value ?? throw new InvalidOperationException("无法识别当前 Windows 用户。");
        }
    }

    internal static string TaskName(string sid) => $"Codex Cockpit - {sid}";

    // Match successful activations by this user only, never arbitrary packaged applications.
    internal static string Subscription(string sid) =>
        $"<QueryList><Query Id=\"0\" Path=\"{Channel}\"><Select Path=\"{Channel}\">" +
        "*[System[Provider[@Name='Microsoft-Windows-Immersive-Shell'] and EventID=1621 " +
        $"and Security[@UserID='{sid}']] and EventData[Data[@Name='ApplicationId']='{AppId}' " +
        "and Data[@Name='Result']='0']]</Select></Query></QueryList>";

    internal static string Definition(string sid, string exe)
    {
        XElement E(string key, object value) => new(Ns + key, value);
        return new XElement(Ns + "Task", new XAttribute("version", "1.2"),
            new XElement(Ns + "RegistrationInfo",
                E("Author", "Codex Cockpit"),
                E("Description", "仅在当前用户打开 Codex 时启动状态条。可在托盘菜单关闭「随 Codex 启动」。"),
                E("Source", Source)),
            E("Triggers", new XElement(Ns + "EventTrigger",
                E("Enabled", true), E("Subscription", Subscription(sid)))),
            E("Principals", new XElement(Ns + "Principal", new XAttribute("id", "CurrentUser"),
                E("UserId", sid), E("LogonType", "InteractiveToken"), E("RunLevel", "LeastPrivilege"))),
            new XElement(Ns + "Settings",
                E("MultipleInstancesPolicy", "IgnoreNew"), E("DisallowStartIfOnBatteries", false),
                E("StopIfGoingOnBatteries", false), E("StartWhenAvailable", false),
                E("AllowStartOnDemand", false), E("Enabled", true), E("Hidden", false),
                E("ExecutionTimeLimit", "PT0S")),
            new XElement(Ns + "Actions", new XAttribute("Context", "CurrentUser"),
                new XElement(Ns + "Exec", E("Command", exe), E("Arguments", Argument),
                    E("WorkingDirectory", Path.GetDirectoryName(exe)!))))
            .ToString(SaveOptions.DisableFormatting);
    }

    private static dynamic Folder()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        service.Connect();
        return service.GetFolder(@"\");
    }

    internal static bool Matches(string xml, string sid, string exe)
    {
        var task = XElement.Parse(xml);
        var action = task.Element(Ns + "Actions")?.Elements().SingleOrDefault();
        var trigger = task.Element(Ns + "Triggers")?.Elements().SingleOrDefault();
        if (task.Element(Ns + "RegistrationInfo")?.Element(Ns + "Source")?.Value != Source ||
            action?.Name != Ns + "Exec" || action.Element(Ns + "Arguments")?.Value != Argument ||
            trigger?.Name != Ns + "EventTrigger" || trigger.Element(Ns + "Subscription")?.Value != Subscription(sid))
            throw new InvalidOperationException("同名任务配置不同，已保留原任务。");
        return string.Equals(action.Element(Ns + "Command")?.Value, exe, StringComparison.OrdinalIgnoreCase)
            && trigger.Element(Ns + "Enabled")?.Value != "false";
    }

    private static bool? Read(dynamic folder, string sid, string exe)
    {
        try
        {
            dynamic task = folder.GetTask(TaskName(sid));
            return Matches((string)task.Xml, sid, exe) && (bool)task.Enabled;
        }
        catch (Exception ex) when (ex.HResult == unchecked((int)0x80070002)) { return null; }
    }

    private static string Executable => Environment.ProcessPath ?? throw new IOException("无法确定程序位置。");
    internal static bool Enabled
    {
        get
        {
            try { return Read(Folder(), UserSid, Executable) == true; }
            catch (Exception) { return false; }
        }
    }

    // TASK_VALIDATE_ONLY asks the OS to parse the definition without installing it.
    internal static void Validate()
    {
        string sid = UserSid;
        dynamic folder = Folder();
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        service.Connect();
        dynamic parsed = service.NewTask(0);
        parsed.XmlText = Definition(sid, Executable);
        if (!Matches((string)parsed.XmlText, sid, Executable))
            throw new InvalidOperationException("Windows 未保留任务配置。");
        folder.RegisterTask(TaskName(sid), Definition(sid, Executable), ValidateOnly, sid, null, Interactive, null);
    }

    internal static bool HasActivation()
    {
        var activation = new EventLogQuery(null, PathType.LogName, Subscription(UserSid))
            { ReverseDirection = true };
        using var log = new EventLogReader(activation);
        using var record = log.ReadEvent();
        return record?.Id == 1621;
    }

    internal static void Set(bool enabled)
    {
        string sid = UserSid, exe = Executable, name = TaskName(sid);
        dynamic folder = Folder();
        bool? current = Read(folder, sid, exe);
        if (!enabled)
        {
            if (current != null) folder.DeleteTask(name, 0);
            return;
        }
        using var channel = new EventLogConfiguration(Channel);
        if (!channel.IsEnabled)
            throw new InvalidOperationException("Windows 应用激活日志未开启。");
        if (current == true) return;
        if (!HasActivation())
            throw new InvalidOperationException("未找到 Codex 的应用激活记录。请先从开始菜单打开 Codex 后重试。");
        folder.RegisterTask(name, Definition(sid, exe), current == null ? Create : Update, sid, null, Interactive, null);
        if (Read(folder, sid, exe) != true) throw new IOException("未能确认 Codex 启动任务。");
    }
}
