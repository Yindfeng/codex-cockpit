using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;

namespace CodexCockpit;

public partial class MainWindow
{
    private bool _fillingCommand;
    private string? _inputHint;

    private readonly System.Windows.Threading.DispatcherTimer _armTimer = new() { Interval = TimeSpan.FromMilliseconds(125) };
    private long _confirmBy;
    private string? _armedSession;

    private void CancelArm()
    {
        _armTimer.Stop();
        _confirmBy = 0;
        _armedSession = null;
    }

    private void ShowArmTime()
    {
        double remaining = (_confirmBy - Environment.TickCount64) / 3000d;
        if (remaining <= 0)
        {
            CancelArm();
            UpdateCompactButton();
            return;
        }
        ArmedRing.StrokeDashArray = new System.Windows.Media.DoubleCollection { 2 * Math.PI * 8.2 / 1.6 * remaining, 40 };
    }

    private void UpdateCompactButton()
    {
        bool working = _reading?.Compacting == true;
        Compact.Content = working ? "正在压缩" : _fillingCommand ? "正在填入" : "填入 /compact";
        QuickCompact.IsEnabled = Compact.IsEnabled = !Acting && !working;
        string hint = working ? "Codex 正在压缩上下文" : "在当前 Codex 输入框填入 /compact，由你确认执行";
        if (working || Acting || _armedSession != _session?.Id || Pct is null or >= 60) CancelArm();
        bool armed = _armTimer.IsEnabled;
        Knob.Fill = Ink(armed ? "Fill" : !working && Pct >= 80 ? "HotFill" : "Track");
        KnobIcon.Stroke = Ink(Pct switch { >= 80 => "OnFill", >= 60 => "WarnFill", _ => "Muted" });
        KnobIcon.Visibility = ShowIf(!working && !armed);
        BusyIcon.Visibility = ShowIf(working);
        ArmedIcon.Visibility = ShowIf(armed);
        Compact.ToolTip = hint;
        string quickHint = armed ? "再点一次填入 /compact" :
            !working && Pct < 60 ? "3 秒内点两次填入 /compact，由你确认执行" : hint;
        QuickCompact.ToolTip = quickHint;
        AutomationProperties.SetName(QuickCompact, quickHint);
        AutomationProperties.SetName(Compact, hint);
    }

    private async void OnCompact(object sender, RoutedEventArgs e)
    {
        if (!Compact.IsEnabled || Acting) return;
        bool fromStrip = sender == QuickCompact;
        if (fromStrip && Pct < 60 && (!_armTimer.IsEnabled || _armedSession != _session?.Id ||
            Environment.TickCount64 >= _confirmBy))
        {
            _confirmBy = Environment.TickCount64 + 3000;
            _armedSession = _session?.Id;
            _armTimer.Start();
            ShowArmTime();
            UpdateCompactButton();
            return;
        }
        CancelArm();
        if (_preview) { UpdateCompactButton(); return; }
        _inputHint = null;
        _fillingCommand = true;
        Paint();
        try
        {
            var frame = _frame;
            var title = _target?.ThreadTitle;
            if (frame == null || _pickerOpen || _questionOpen || !Monitoring) { _inputHint = DesktopCompact.Unavailable; return; }

            // A periodic probe can be using the provider. Retry discovery only, never a write.
            for (int i = 0; i < 5; i++)
            {
                var target = await Task.Run(Anchor.Locate, _closed.Token);
                if (!Monitoring || _pickerOpen || !IsVisible) return;
                if (fromStrip ? Flyout.IsOpen || !QuickCompact.IsVisible : !Flyout.IsOpen || _page != "overview") return;
                if (target == null || target.QuestionOpen || target.Handle != frame.Handle) break;
                if (target.Editor == null)
                {
                    await Task.Delay(100, _closed.Token);
                    continue;
                }
                if (title != null && target.ThreadTitle != title) break;
                // Only hand focus back from our own window after locating the editor.
                var foreground = GetForegroundWindow();
                if (foreground == new WindowInteropHelper(this).Handle ||
                    foreground == (PresentationSource.FromVisual(Compact) as HwndSource)?.Handle)
                    SetForegroundWindow(frame.Handle);
                _inputHint = await Task.Run(() => DesktopCompact.Fill(target), _closed.Token);
                if (!fromStrip && _inputHint == null && _page == "overview") Flyout.IsOpen = false;
                return;
            }
            _inputHint = DesktopCompact.Unavailable;
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
        catch (Exception) { _inputHint = DesktopCompact.Unavailable; }
        finally
        {
            _fillingCommand = false;
            if (!_closed.IsCancellationRequested)
            {
                Paint();
                if (fromStrip && _inputHint != null && !Flyout.IsOpen) Tell(_inputHint);
            }
        }
    }
}
