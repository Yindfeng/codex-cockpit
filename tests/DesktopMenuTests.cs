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
    // Real UIA provider and client, but no Codex, keystrokes or user-visible interaction.
    internal static void Run()
    {
        int compacts = 0, sends = 0;
        var menu = new ListBox();
        var option = new Button { Content = "/压缩" };
        AutomationProperties.SetName(option, "/压缩 压缩此线程的上下文");
        AutomationProperties.SetIsOffscreenBehavior(option, IsOffscreenBehavior.Onscreen);
        option.Click += (_, _) => compacts++;
        var other = new Button { Content = "Send" };
        other.Click += (_, _) => sends++;
        menu.Items.Add(option);
        menu.Items.Add(other);
        var host = new Window { Content = menu, Width = 280, Height = 150, Left = -30000, Top = -30000,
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
                var area = root.Current.BoundingRectangle;
                if (DesktopCompact.FindMenuAction(root, new Rect(0,0,40,40), () => true) != null)
                    throw new Exception("Side panel matched");
                var action = DesktopCompact.FindMenuAction(root, area, () => true);
                if (action == null) throw new Exception("No matching command");
                action();
            });
            var timer = Stopwatch.StartNew();
            while (!work.IsCompleted || compacts == 0)
            {
                if (work.IsFaulted) work.GetAwaiter().GetResult();
                if (timer.ElapsedMilliseconds > 15000) throw new TimeoutException($"Command invocation, worker {work.Status}, clicks {compacts}/{sends}");
                var frame = new DispatcherFrame();
                var pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
                pulse.Tick += (_, _) => { pulse.Stop(); frame.Continue = false; };
                pulse.Start();
                Dispatcher.PushFrame(frame);
            }
            if (compacts != 1 || sends != 0) throw new Exception("Unexpected menu invocation");
            Console.WriteLine("OK  Offscreen native Chinese compact command invoked once, Send untouched");
        }
        finally { host.Close(); }
    }
}
