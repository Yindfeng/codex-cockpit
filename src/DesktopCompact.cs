using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace CodexCockpit;

// Only used after an explicit active-writer rejection at thread/resume, before any compact request.
internal static class DesktopCompact
{
    internal interface IComposer
    {
        bool IsCurrent();
        void Focus();
        string Text { get; }
        void Filter(string value);
        Action? FindCommand();
    }

    internal static bool MatchesCommand(string label)
    {
        string name = string.Join(' ', label.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.StartsWith('/')) name = name[1..];
        name = name.TrimEnd('.', '。').ToLowerInvariant();
        if (name.StartsWith("压缩 压缩", StringComparison.Ordinal)) name = name[3..];
        if (name.StartsWith("compact compact ", StringComparison.Ordinal)) name = name[8..];
        return name is "compact" or "compact context" or "compact conversation" or "compact conversation context"
            or "compact this thread's context" or "compact this thread’s context" or "compact the current chat’s context"
            or "compact the current chat's context" or "compact this chat's context" or "compact this chat’s context"
            or "压缩" or "压缩上下文" or "压缩此线程的上下文" or "压缩此会话的上下文" or "压缩此对话的上下文"
            or "压缩此聊天的上下文" or "压缩当前对话的上下文" or "压缩当前聊天的上下文" or "压缩当前会话的上下文";
    }

    internal static bool SameChat(IReadOnlyList<SessionInfo> sessions, SessionInfo expected, string? title) =>
        !string.IsNullOrWhiteSpace(title) && title.Trim() == expected.Title.Trim() &&
        CardModel.Choose(sessions, null, title) is { Mode: "窗口会话", Session.Id: var id } && id == expected.Id;

    internal static async Task SelectAsync(IComposer composer, Func<bool> idle, CancellationToken token)
    {
        string owned = "";
        bool invoked = false;
        void Check()
        {
            token.ThrowIfCancellationRequested();
            if (!composer.IsCurrent())
                throw new InvalidOperationException("当前会话或焦点已变化，已停止操作。");
            if (composer.Text.TrimEnd('\r', '\n') != owned)
                throw new InvalidOperationException("输入框中有草稿或内容已变化。请先保留草稿并清空输入框，再点击压缩。");
        }
        try
        {
            token.ThrowIfCancellationRequested();
            if (!idle()) throw new InvalidOperationException("会话非空闲，未执行压缩。");
            composer.Focus();
            Check();
            // Never send a chat turn or simulate Enter. Invoke only the built-in menu entry.
            foreach (string filter in new[] { "/", "/压缩", "/compact" })
            {
                Check();
                composer.Filter(filter);
                owned = filter;
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    await Task.Delay(110, token);
                    Check();
                    var command = composer.FindCommand();
                    if (command == null) continue;
                    if (!idle()) throw new InvalidOperationException("会话已开始运行，未提交压缩。");
                    Check();
                    invoked = true;
                    command();
                    return;
                }
            }
            throw new InvalidOperationException("未找到可直接执行的压缩菜单项。请在原会话中输入 /，选择「压缩」或 /compact。");
        }
        finally
        {
            // Never erase changes made by the user, including after a switch to another thread.
            if (!invoked && owned.Length != 0)
                try
                {
                    if (composer.IsCurrent() && composer.Text.TrimEnd('\r', '\n') == owned)
                        composer.Filter("");
                }
                catch (Exception) { /* The application may have closed. */ }
        }
    }

    internal static async Task RunAsync(SessionInfo session, DockTarget target, IntPtr cockpit,
        string home, CancellationToken ct)
    {
        var source = new Telemetry(home);
        var initial = source.Read(session);
        if (initial is not { Busy: false, Compacting: false, Used: > 0 })
            throw new InvalidOperationException("会话状态已变化，请在空闲时再试。");
        if (target.Editor == null || target.ChatTitle == null || target.Composer == null ||
            !SameChat(source.Sessions(int.MaxValue), session, target.ThreadTitle))
            throw new ActiveWriterException();

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var composer = new WindowComposer(target, cockpit, session.Title);
            await SelectAsync(composer, () => source.Read(session) is { Busy: false, Compacting: false, Used: > 0 },
                stop.Token);
        }
        catch (Exception e) when (e is ExternalException or ElementNotAvailableException or ElementNotEnabledException)
        {
            throw new InvalidOperationException("无法确认桌面命令执行结果。请在原会话查看压缩状态。");
        }

        // Invoking the menu only acknowledges dispatch. Wait for a new completion in this thread.
        await WaitForReceipt(() => source.Read(session), initial.CompactionCompleted, DateTimeOffset.UtcNow.AddMinutes(3), ct);
    }

    internal static async Task WaitForReceipt(Func<Reading> read, DateTimeOffset? previous,
        DateTimeOffset deadline, CancellationToken ct)
    {
        var startDeadline = DateTimeOffset.UtcNow.AddSeconds(12);
        bool started = false;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var sample = read();
            if (sample.CompactionCompleted is { } end && (previous == null || end > previous) &&
                !sample.Busy && !sample.Compacting) return;
            started |= sample.Busy || sample.Compacting;
            if (!started && DateTimeOffset.UtcNow >= startDeadline)
                throw new InvalidOperationException("未检测到压缩开始，请查看原会话中是否有待确认的命令。");
            await Task.Delay(400, ct);
        }
        throw new InvalidOperationException("已调用桌面压缩命令，未收到完成记录。请在原会话查看结果，避免重复提交。");
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);

    private sealed class WindowComposer(DockTarget target, IntPtr cockpit, string title) : IComposer
    {
        private readonly AutomationElement _editor = target.Editor!;
        private readonly AutomationElement _root = AutomationElement.FromHandle(target.Handle);
        private ValuePattern? _value;

        private bool SameWindow() => GetForegroundWindow() == target.Handle &&
            !target.ChatTitle!.Current.IsOffscreen && target.ChatTitle.Current.Name.Trim() == title.Trim() &&
            !_editor.Current.IsOffscreen && _editor.Current.BoundingRectangle.IntersectsWith(target.Composer!.Value);

        public bool IsCurrent() => SameWindow() && _editor.Current.HasKeyboardFocus;
        public void Focus()
        {
            if (GetForegroundWindow() == cockpit) SetForegroundWindow(target.Handle);
            if (!SameWindow() || !_editor.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) ||
                pattern is not ValuePattern value || value.Current.IsReadOnly)
                throw new InvalidOperationException("无法确认当前 Codex 输入框，未执行压缩。");
            _value = value;
            if (Text.TrimEnd('\r','\n').Length != 0 || HasAttachments())
                throw new InvalidOperationException("输入框中有草稿，请先保存并清空输入框，再点击压缩。");
            _editor.SetFocus();
        }

        private bool HasAttachments()
        {
            if (target.ComposerControls == null) return true;
            foreach (AutomationElement button in target.ComposerControls.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
            {
                string label = button.Current.Name;
                if (button.Current.IsEnabled && (label is "发送" or "发送消息" or "Send" or "Send message" ||
                    label.StartsWith("移除") || label.StartsWith("删除附件") ||
                    label.StartsWith("Remove ", StringComparison.OrdinalIgnoreCase))) return true;
            }
            return false;
        }

        public string Text => _value!.Current.Value;
        public void Filter(string value) => _value!.SetValue(value);

        public Action? FindCommand()
        {
            var input = target.Composer!.Value;
            var area = new Rect(input.Left, target.Window.Top, input.Width, input.Bottom - target.Window.Top);
            return FindMenuAction(_root, area, IsCurrent);
        }
    }

    internal static Action? FindMenuAction(AutomationElement root, Rect area, Func<bool> stillCurrent)
    {
        var candidates = new OrCondition(new[] { ControlType.ListItem, ControlType.MenuItem, ControlType.Button }
            .Select(type => (System.Windows.Automation.Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, type)).ToArray());
        AutomationElement? found = null;
        // Keep this query local to the chat column. Ignore offscreen and side-panel commands.
        {
            var cache = new CacheRequest();
            cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            using (cache.Activate())
            foreach (AutomationElement entry in root.FindAll(TreeScope.Descendants, candidates))
            {
                var box = entry.Cached.BoundingRectangle;
                if (entry.Cached.IsOffscreen || box.IsEmpty || box.Width <= 0 || box.Height <= 0 ||
                    !area.Contains(new Point(box.Left + box.Width / 2, box.Top + box.Height / 2))) continue;
                if (!MatchesCommand(entry.Current.Name) || !InMenu(entry)) continue;
                if (found != null)
                {
                    // A list row and its inner button can expose the same command.
                    if (Contains(entry, found)) continue;
                    if (!Contains(found, entry))
                        throw new InvalidOperationException("检测到多个压缩菜单项，已停止操作。");
                }
                found = entry;
            }
        }
        if (found == null) return null;
        return () =>
        {
            if (!found.Current.IsEnabled || found.Current.IsOffscreen || !MatchesCommand(found.Current.Name) ||
                !InMenu(found) || !stillCurrent())
                throw new InvalidOperationException("压缩选项已变化，未提交。");
            if (found.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke))
                ((InvokePattern)invoke).Invoke();
            else if (found.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select))
                ((SelectionItemPattern)select).Select();
            else throw new InvalidOperationException("桌面端未开放此菜单的执行操作，请手动选择 /compact。");
        };
    }

    private static bool Contains(AutomationElement ancestor, AutomationElement entry)
    {
        for (var node = TreeWalker.RawViewWalker.GetParent(entry); node != null;
             node = TreeWalker.RawViewWalker.GetParent(node))
        {
            if (Automation.Compare(ancestor, node)) return true;
            if (node.Current.ControlType == ControlType.Window) break;
        }
        return false;
    }

    private static bool InMenu(AutomationElement entry)
    {
        if (entry.Current.ControlType == ControlType.MenuItem || entry.Current.ControlType == ControlType.ListItem)
            return true;
        for (var node = TreeWalker.RawViewWalker.GetParent(entry); node != null;
             node = TreeWalker.RawViewWalker.GetParent(node))
        {
            var type = node.Current.ControlType;
            if (type == ControlType.Menu || type == ControlType.List) return true;
            if (type == ControlType.Window || type == ControlType.Document) break;
        }
        return false;
    }
}
