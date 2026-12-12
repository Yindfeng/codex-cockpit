using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace CodexCockpit;

internal static class DesktopMenuTests
{
    internal static void Run()
    {
        int changes = 0, sends = 0;
        var editor = new TextBox();
        editor.TextChanged += (_, _) => changes++;
        var send = new Button { Content = "Send", IsDefault = true };
        send.Click += (_, _) => sends++;
        var panel = new StackPanel { Children = { editor, send } };
        var host = new Window { Content = panel, Width = 280, Height = 150, Left = -30000, Top = -30000,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
            WindowStartupLocation = WindowStartupLocation.Manual };
        try
        {
            host.Show();
            host.Dispatcher.Invoke(() => host.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            var hwnd = new WindowInteropHelper(host).Handle;
            var work = Task.Run(() =>
            {
                var root = AutomationElement.FromHandle(hwnd);
                var field = root.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                string? Fill() => DesktopCompact.FillEditor(field, () => true, () => false);
                if (Fill() != null || Fill() != DesktopCompact.Occupied)
                    throw new Exception("Unexpected command draft result");
            });
            var timer = Stopwatch.StartNew();
            while (!work.IsCompleted)
            {
                if (timer.ElapsedMilliseconds > 15000) throw new TimeoutException("Editor not responding");
                var frame = new DispatcherFrame();
                var pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
                pulse.Tick += (_, _) => { pulse.Stop(); frame.Continue = false; };
                pulse.Start();
                Dispatcher.PushFrame(frame);
            }
            work.GetAwaiter().GetResult();
            if (changes != 1 || editor.Text != "/compact" || sends != 0)
                throw new Exception("Unexpected edit or submission");
            Console.WriteLine("OK  Offscreen native editor received /compact exactly once, Send untouched");
        }
        finally { host.Close(); }
    }
}
