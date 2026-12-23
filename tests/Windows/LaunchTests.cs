using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace CodexCockpit;
internal static class LaunchTests
{
    internal static void Run(Action<bool, string> check, bool validate)
    {
        const string sid = "S-1-5-21-1-2-3-1000", exe = @"C:\Test & 测试\CodexCockpit.exe";
        var xml = CodexLaunch.Definition(sid, exe);
        var task = XElement.Parse(xml);
        var ns = task.Name.Namespace;
        var trigger = task.Element(ns + "Triggers")!.Elements().Single();
        var query = XElement.Parse(trigger.Element(ns + "Subscription")!.Value);
        check(trigger.Name == ns + "EventTrigger", "single event trigger, no login or boot");
        check(query.Descendants("Select").Single().Value.Contains("EventID=1621") &&
            query.Value.Contains(sid) && query.Value.Contains(CodexLaunch.AppId) &&
            query.Value.Contains("Data[@Name='Result']='0'"), "Codex activation scope");
        check(task.Descendants(ns + "UserId").Single().Value == sid &&
            task.Descendants(ns + "RunLevel").Single().Value == "LeastPrivilege" &&
            task.Descendants(ns + "LogonType").Single().Value == "InteractiveToken", "interactive user");
        check(CodexLaunch.Matches(xml, sid, exe) && !CodexLaunch.Matches(xml, sid, exe + ".old"), "path and XML escaping");
        bool rejected = false;
        try { CodexLaunch.Matches(xml.Replace(CodexLaunch.AppId, "other"), sid, exe); }
        catch (InvalidOperationException) { rejected = true; }
        check(rejected, "do not adopt unrelated task");
        Console.WriteLine("OK  User-scoped Codex activation only, identity guard and executable path");
        if (!validate) return;
        CodexLaunch.Validate();
        Console.WriteLine("OK  Task Scheduler XML validation only, no task installed");
        Console.WriteLine(CodexLaunch.HasActivation() ? "OK  Windows event query matched Codex activation 1621" :
            "No matching Codex activation in the local event log");
    }
}
