using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace CodexCockpit;

public partial class MainWindow
{
    private void Disarm()
    {
        if (_armed != null) Toast.IsOpen = false;
        _armed = null;
        _until = 0;
    }

    private void DrawKnob()
    {
        long ticks = Environment.TickCount64;
        bool working = Working;
        bool busy = _reading?.Busy == true;
        bool disabled = Acting || working || busy || _session == null || _reading?.Used is not > 0;
        if (disabled || _armed != _session?.Id || ticks >= _until) Disarm();
        bool armed = _armed != null;
        var tone = CardModel.ContextTone(Pct);
        Knob.Set(working ? Dial.Face.Working : armed ? Dial.Face.Armed : Dial.Face.Idle,
            Ink(armed || tone == "Accent" ? "Bar" : tone), (Pct ?? 0) / 100d,
            armed ? Math.Clamp((_until - ticks) / 3000d, 0, 1) : ticks % 1300 / 1300d);
        Compact.IsEnabled = !disabled;
        string hint = working ? "正在压缩上下文" : busy ? "会话正在运行，结束后可压缩" :
            disabled ? "等待可用的上下文数据" :
            armed ? "再次点击确认压缩" : _mode == "最近活动" ? "先确认要压缩的会话" :
            Pct >= 60 ? "立即压缩当前会话" : "点击两次压缩上下文";
        Compact.ToolTip = $"{hint}\n{CurrentName}\n压缩会调用 Codex，可能消耗额度。";
        AutomationProperties.SetName(Compact, hint);
        if ((armed || working) && IsVisible && Monitoring) _animation.Start(); else _animation.Stop();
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
        if (Pct is not >= 60 && (_armed != session.Id || Environment.TickCount64 >= _until))
        {
            _armed = session.Id;
            _until = Environment.TickCount64 + 3000;
            Tell($"3 秒内再次点击确认压缩 · {CurrentName}", 3);
            DrawKnob();
            return;
        }
        _ = CompactThread(session);
    }

    private async Task CompactThread(SessionInfo session)
    {
        if (_preview || Acting) return;
        Disarm();
        if (!Compact.IsEnabled || session.Id != _session?.Id || _reading?.Busy == true)
        {
            Tell("会话状态已变，请重新确认。");
            return;
        }
        _compacting = session.Id;
        Paint();
        try
        {
            if (_mode == "窗口会话")
            {
                var visible = await Task.Run(Anchor.Locate);
                if (CardModel.Choose(_sessions, null, visible?.ThreadTitle).Session?.Id != session.Id ||
                    string.IsNullOrWhiteSpace(visible?.ThreadTitle) || visible.ThreadTitle.Trim() != session.Title.Trim())
                {
                    Tell("窗口中的会话已变化，请重新选择。");
                    return;
                }
            }
            await _rpc.CompactAsync(session.Id, _closed.Token);
            Tell($"已压缩 · {Clean(session.Title, 40)}");
        }
        catch (Exception ex)
        {
            if (!Monitoring || !IsVisible) return;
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
