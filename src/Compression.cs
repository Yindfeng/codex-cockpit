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

    private void UpdateCompactButton()
    {
        bool working = _reading?.Compacting == true;
        Compact.Content = working ? "正在压缩" : _fillingCommand ? "正在填入" : "填入 /compact";
        Compact.IsEnabled = !Acting && !working;
        string hint = working ? "Codex 正在压缩上下文" : "在当前 Codex 输入框填入 /compact，由你确认执行";
        Compact.ToolTip = hint;
        AutomationProperties.SetName(Compact, hint);
    }

    private async void OnCompact(object sender, RoutedEventArgs e)
    {
        if (!Compact.IsEnabled || Acting || _preview) return;
        _inputHint = null;
        _fillingCommand = true;
        Paint();
        try
        {
            var frame = _frame;
            var title = _target?.ThreadTitle;
            if (frame == null || _pickerOpen || !Monitoring) { _inputHint = DesktopCompact.Unavailable; return; }

            // A periodic probe can be using the provider. Retry discovery only, never a write.
            for (int i = 0; i < 5; i++)
            {
                var target = await Task.Run(Anchor.Locate, _closed.Token);
                if (!Flyout.IsOpen || _page != "overview" || !Monitoring || _pickerOpen) return;
                if (target == null || target.Handle != frame.Handle) break;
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
                if (_inputHint == null && _page == "overview") Flyout.IsOpen = false;
                return;
            }
            _inputHint = DesktopCompact.Unavailable;
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
        catch (Exception) { _inputHint = DesktopCompact.Unavailable; }
        finally
        {
            _fillingCommand = false;
            if (!_closed.IsCancellationRequested) Paint();
        }
    }
}
