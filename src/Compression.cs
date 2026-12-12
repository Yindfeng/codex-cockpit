using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;

namespace CodexCockpit;

public partial class MainWindow
{
    private void DrawKnob()
    {
        long ticks = Environment.TickCount64;
        bool working = Working;
        bool busy = _reading?.Busy == true;
        bool disabled = Acting || working || busy || _session == null || _reading?.Used is not > 0;
        var tone = CardModel.ContextTone(Pct);
        Knob.Set(working ? Dial.Face.Working : Dial.Face.Idle, Ink(tone == "Accent" ? "Bar" : tone),
            (Pct ?? 0) / 100d, working ? ticks % 1300 / 1300d : 0);
        Compact.IsEnabled = !disabled;
        string hint = working ? "正在压缩上下文" : busy ? "会话正在运行，结束后可压缩" :
            disabled ? "等待可用的上下文数据" :
            _mode == "最近活动" ? "先确认要压缩的会话" : "单击压缩此会话";
        Compact.ToolTip = $"{hint}\n{CurrentName}\n压缩会调用 Codex，可能消耗额度。";
        AutomationProperties.SetName(Compact, hint);
        if (working && IsVisible && Monitoring) _animation.Start(); else _animation.Stop();
    }

    private void OnCompact(object sender, RoutedEventArgs e)
    {
        if (!Compact.IsEnabled || _session is not { } session) return;
        // A fallback based on recency can be unrelated to the visible conversation.
        if (_mode == "最近活动")
        {
            Start("compact", Compact, "确认要压缩的会话", 335);
            Note("未匹配到当前窗口，最近活动的会话为");
            Note(CurrentName + "  ·  " + session.Id[^Math.Min(8, session.Id.Length)..], "Text");
            Note("压缩会用摘要替代部分历史，可能消耗额度。");
            Line();
            Row("切换会话", () => OpenSessions(this, new()));
            Row("压缩此会话", () => { Flyout.IsOpen = false; _ = CompactThread(session); });
            Present();
            return;
        }
        _ = CompactThread(session);
    }

    private async Task<DockTarget?> VisibleChat(IntPtr? handle)
    {
        // A periodic positioning probe can be using the accessibility provider at click time.
        // Retry only missing metadata, never an actual mismatch or a submitted request.
        for (int i = 0; i < 5; i++)
        {
            var target = await Task.Run(Anchor.Locate);
            if (target == null || target.Handle != handle) return null;
            if (target.ThreadTitle != null && target.Editor != null) return target;
            await Task.Delay(100, _closed.Token);
        }
        return null;
    }

    private async Task CompactThread(SessionInfo session)
    {
        if (_preview || Acting) return;
        if (!Compact.IsEnabled || session.Id != _session?.Id || _reading?.Busy == true)
        {
            Tell("会话状态已变，请重新确认。");
            return;
        }
        var handle = _frame?.Handle;
        var cockpit = new WindowInteropHelper(this).Handle;
        _compacting = session.Id;
        Paint();
        try
        {
            if (_mode == "窗口会话")
            {
                var visible = await VisibleChat(handle);
                if (visible == null || !DesktopCompact.SameChat(_sessions, session, visible.ThreadTitle))
                    throw new InvalidOperationException("当前会话已变化，请重新选择。");
            }
            try { await _rpc.CompactAsync(session.Id, _closed.Token); }
            catch (ActiveWriterException)
            {
                // No compact request was sent. Only the same visible chat can take the desktop path.
                var target = await VisibleChat(handle);
                if (target == null || _session?.Id != session.Id ||
                    !Monitoring || _pickerOpen || !DesktopCompact.SameChat(_sessions, session, target.ThreadTitle))
                    throw;
                await Task.Run(() => DesktopCompact.RunAsync(session, target, cockpit, _codexHome, _closed.Token));
            }
            if (_session?.Id == session.Id) Tell($"已压缩 · {Clean(session.Title, 40)}");
        }
        catch (Exception ex)
        {
            if (!Monitoring || !IsVisible || _session?.Id != session.Id) return;
            Start("failed", Compact, "未确认压缩完成", 328);
            Note(Clean(session.Title, 50), "Text");
            Note(ErrorText(ex));
            if (ex.Message.Contains("/compact", StringComparison.Ordinal))
            {
                Line();
                Row("复制 /compact", () =>
                {
                    try
                    {
                        Clipboard.SetText("/compact");
                        Tell("已复制，请粘贴到原会话的输入框并发送。");
                    }
                    catch (System.Runtime.InteropServices.COMException) { Tell("剪贴板忙，请在原会话输入 /compact。"); }
                });
            }
            Present();
        }
        finally
        {
            _compacting = null;
            Paint();
            _ = Refresh();
        }
    }
}
