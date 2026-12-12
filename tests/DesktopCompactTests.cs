using System;
using System.Threading.Tasks;

namespace CodexCockpit;

internal static class DesktopCompactTests
{
    private sealed class Fake : DesktopCompact.IComposer
    {
        public bool Focused, Switched, Typing;
        public int Calls, Writes;
        public string Text { get; set; } = "";
        public bool IsCurrent() => Focused && !Switched;
        public void Focus() => Focused = true;
        public void Filter(string value) { Writes++; Text = value; }
        public Action? FindCommand()
        {
            if (Typing) Text += "draft";
            return () => Calls++;
        }
    }

    internal static void Run()
    {
        void Check(bool ok) { if (!ok) throw new Exception("Desktop compression guard"); }
        var a = new SessionInfo("a", "Current", "", "", DateTime.UtcNow);
        var b = a with { Id = "b" };
        Check(DesktopCompact.SameChat([a], a, "Current"));
        Check(!DesktopCompact.SameChat([a,b], a, "Current"));
        Check(!DesktopCompact.SameChat([a], a, "Elsewhere"));
        foreach (var label in new[] { "/compact", "Compact context", "/压缩 压缩此线程的上下文", "压缩上下文" })
            Check(DesktopCompact.MatchesCommand(label));
        foreach (var label in new[] { "Send", "Compress archive", "压缩文件", "Compact files", "Run /compact" })
            Check(!DesktopCompact.MatchesCommand(label));
        void Fail(Task action)
        {
            try { action.GetAwaiter().GetResult(); }
            catch (InvalidOperationException) { return; }
            throw new Exception("Unexpected command success");
        }
        var editor = new Fake();
        DesktopCompact.SelectAsync(editor, () => true, default).GetAwaiter().GetResult();
        Check(editor.Calls == 1 && editor.Writes == 1);
        var draft = new Fake { Text = "draft" };
        Fail(DesktopCompact.SelectAsync(draft, () => true, default));
        Check(draft.Text == "draft" && draft.Writes == 0 && draft.Calls == 0);
        var typing = new Fake { Typing = true };
        Fail(DesktopCompact.SelectAsync(typing, () => true, default));
        Check(typing.Text == "/draft" && typing.Calls == 0);
        var switched = new Fake { Switched = true };
        Fail(DesktopCompact.SelectAsync(switched, () => true, default));
        Check(switched.Calls == 0 && switched.Writes == 0);
        var busy = new Fake();
        Fail(DesktopCompact.SelectAsync(busy, () => false, default));
        Check(!busy.Focused && busy.Calls == 0 && busy.Writes == 0);
        var late = new Fake();
        Fail(DesktopCompact.SelectAsync(late, () => late.Writes == 0, default));
        Check(late.Text == "" && late.Calls == 0);
        var old = DateTimeOffset.UtcNow.AddHours(-1);
        var r = new Reading(100, 1000, null, null, null, false, false, null) { CompactionCompleted = old };
        Fail(DesktopCompact.WaitForReceipt(() => r, old, DateTimeOffset.UtcNow.AddMilliseconds(50), default));
        DesktopCompact.WaitForReceipt(() => r with { CompactionCompleted = DateTimeOffset.UtcNow }, old,
            DateTimeOffset.UtcNow.AddSeconds(2), default).GetAwaiter().GetResult();
        Console.WriteLine("OK  Native compact command, unique chat, draft, focus, busy and fresh receipt guards");
    }
}
