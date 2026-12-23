using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace CodexCockpit;

internal static class PickerIntegrationTests
{
    // Publish a real UI Automation property without opening a popup or moving focus.
    private sealed class FixtureCombo : ComboBox
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new FixturePeer(this);
    }

    private sealed class FixturePeer(FixtureCombo owner) : FrameworkElementAutomationPeer(owner), IExpandCollapseProvider
    {
        internal bool Queried { get; private set; }
        private ExpandCollapseState _state = ExpandCollapseState.Collapsed;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ComboBox;
        public override object? GetPattern(PatternInterface pattern) =>
            pattern == PatternInterface.ExpandCollapse ? this : base.GetPattern(pattern);
        public ExpandCollapseState ExpandCollapseState
        {
            get { Queried = true; return _state; }
        }
        public void Expand() => Set(ExpandCollapseState.Expanded);
        public void Collapse() => Set(ExpandCollapseState.Collapsed);
        private void Set(ExpandCollapseState value)
        {
            var previous = _state;
            _state = value;
            RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, previous, value);
        }
    }

    internal static void Run()
    {
        var other = new FixtureCombo();
        AutomationProperties.SetName(other, "添加文件");
        var combo = new FixtureCombo();
        AutomationProperties.SetName(combo, "选择 ChatGPT 模型");
        var skip = new Button { Content = "跳过", Height = 26, VerticalAlignment = VerticalAlignment.Bottom };
        var question = new GroupBox { Height = 115, Content = skip };
        var composer = new GroupBox { Height = 92, Content = new StackPanel { Children = { other, combo } } };
        AutomationProperties.SetAutomationId(composer, "composer");
        var host = new Window
        {
            Content = new StackPanel { Children = { question, composer } },
            Width = 420, Height = 360, ShowActivated = false, ShowInTaskbar = false,
            WindowStyle = WindowStyle.None, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -30000, Top = -30000, Focusable = false
        };
        var previous = Application.Current.ShutdownMode;
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        using var stop = new CancellationTokenSource();
        try
        {
            host.Show();
            host.UpdateLayout();
            // Drain outstanding layout work before the cross-thread UIA request needs the dispatcher.
            host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var handle = new WindowInteropHelper(host).Handle;
            bool DetectQuestion()
            {
                host.UpdateLayout();
                double scale = VisualTreeHelper.GetDpi(host).DpiScaleX;
                var query = Task.Run(() =>
                {
                    var root = AutomationElement.FromHandle(handle);
                    var prompt = root.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.AutomationIdProperty, "composer"));
                    var bounds = prompt.Current.BoundingRectangle;
                    return QuestionPanel.Detected(prompt, bounds, bounds, root.Current.BoundingRectangle, scale);
                });
                var clock = Stopwatch.StartNew();
                while (!query.IsCompleted && clock.ElapsedMilliseconds < 5000)
                {
                    host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Thread.Sleep(5);
                }
                if (!query.IsCompleted) throw new TimeoutException("Question UIA");
                return query.GetAwaiter().GetResult();
            }
            if (!DetectQuestion()) throw new InvalidOperationException("Question panel with skip button not detected");
            question.Visibility = Visibility.Collapsed;
            if (DetectQuestion()) throw new InvalidOperationException("Stale question panel");
            Console.WriteLine("OK  Native UIA question panel with skip button, removal and recovery");
            var peer = (FixturePeer)UIElementAutomationPeer.CreatePeerForElement(combo);
            long expandedAt = 0;
            int progress = 0;
            var worker = Task.Run(() =>
            {
                var root = AutomationElement.FromHandle(handle);
                using var picker = new ModelPicker(open =>
                {
                    if (open) Interlocked.Exchange(ref expandedAt, Stopwatch.GetTimestamp());
                    Interlocked.CompareExchange(ref progress, open ? 1 : 2, open ? 0 : 1);
                });
                do { picker.Track(root); } while (!stop.Token.WaitHandle.WaitOne(100));
            });
            void Wait(Func<bool> predicate, string phase)
            {
                var clock = Stopwatch.StartNew();
                while (!predicate())
                {
                    if (worker.IsFaulted) worker.GetAwaiter().GetResult();
                    if (clock.ElapsedMilliseconds > 5000) throw new TimeoutException("Picker UIA: " + phase);
                    host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Thread.Sleep(5);
                }
            }
            try
            {
                Wait(() => peer.Queried, "discover");
                long start = Stopwatch.GetTimestamp();
                peer.Expand();
                Wait(() => Volatile.Read(ref progress) == 1, "expand");
                Console.WriteLine($"    Picker expansion detected in {Stopwatch.GetElapsedTime(start, Interlocked.Read(ref expandedAt)).TotalMilliseconds:F0} ms");
                peer.Collapse();
                Wait(() => Volatile.Read(ref progress) == 2, "collapse");
            }
            finally
            {
                stop.Cancel();
                Wait(() => worker.IsCompleted, "dispose");
                worker.GetAwaiter().GetResult();
            }
            Console.WriteLine("OK  Offscreen WPF model picker discovery, expansion and collapse via Windows UIA");
        }
        finally
        {
            host.Close();
            Application.Current.ShutdownMode = previous;
        }
    }
}
