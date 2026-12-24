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

    private sealed class RichEdit : TextBox
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new RichPeer(this);
    }

    private sealed class RichPeer(RichEdit edit) : TextBoxAutomationPeer(edit)
    {
        protected override string GetClassNameCore() => "ProseMirror";
    }

    // Publish an extra layout node, as in the nested Electron input wrappers.
    private sealed class Wrapper : ContentControl
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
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
            double scale = VisualTreeHelper.GetDpi(host).DpiScaleX;
            T Query<T>(Func<T> read)
            {
                host.UpdateLayout();
                var query = Task.Run(read);
                // Keep the provider thread pumping for the entire cross-thread
                // request. Sleeping between dispatcher calls stalls UIA callbacks.
                var frame = new DispatcherFrame();
                var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                timeout.Tick += (_, _) => frame.Continue = false;
                timeout.Start();
                _ = query.ContinueWith(_ => host.Dispatcher.BeginInvoke(() => frame.Continue = false),
                    TaskScheduler.Default);
                Dispatcher.PushFrame(frame);
                timeout.Stop();
                if (!query.IsCompleted) throw new TimeoutException("Question UIA");
                return query.GetAwaiter().GetResult();
            }
            bool DetectQuestion() => Query(() =>
            {
                var root = AutomationElement.FromHandle(handle);
                var prompt = root.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "composer"));
                var bounds = prompt.Current.BoundingRectangle;
                return QuestionPanel.Detected(prompt, bounds, bounds, root.Current.BoundingRectangle, scale);
            });
            if (!DetectQuestion()) throw new InvalidOperationException("Question panel with skip button not detected");
            question.Visibility = Visibility.Collapsed;
            if (DetectQuestion()) throw new InvalidOperationException("Stale question panel");
            var stack = (StackPanel)host.Content;
            stack.Children.Remove(composer);
            stack.Children.Add(new TextBlock { Height = 1, Text = " " });
            stack.Children.Add(new TextBlock { Height = 1, Text = " " });
            FrameworkElement wrapped = composer;
            for (int i = 0; i < 5; i++)
                wrapped = new Wrapper { Content = wrapped, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            stack.Children.Add(wrapped);
            var reply = new TextBox { Height = 24, VerticalAlignment = VerticalAlignment.Bottom };
            var next = new Button { Content = "Send reply", Height = 26, VerticalAlignment = VerticalAlignment.Bottom };
            var option = new RadioButton { Content = "2" };
            var ordinary = new Button { Content = "Copy", Height = 26, VerticalAlignment = VerticalAlignment.Bottom };
            for (int cycle = 0; cycle < 12; cycle++)
            {
                question.Content = (cycle % 3) switch { 0 => (FrameworkElement)reply, 1 => next, _ => option };
                question.Visibility = Visibility.Visible;
                if (!DetectQuestion()) throw new InvalidOperationException($"Missed nested question {cycle}");
                question.Content = ordinary;
                if (DetectQuestion()) throw new InvalidOperationException("Ordinary action is not a question");
                question.Visibility = Visibility.Collapsed;
                if (DetectQuestion()) throw new InvalidOperationException("Stale nested question");
            }
            Console.WriteLine("OK  Native UIA skip, 12 nested question/ordinary action/removal cycles");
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

            // Exercise the real cold scan and cached editor path. Both fields
            // advertise the same editor class, with the reply first in tree order.
            var editor = new RichEdit();
            var promptBox = new Wrapper { Content = editor, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch };
            var answerBox = new Wrapper { Content = new RichEdit(), Height = 20, Width = 280,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
            var layout = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            layout.Children.Add(answerBox);
            layout.Children.Add(promptBox);
            host.Content = layout;
            DockTarget Inspect() => Query(() =>
            {
                var rect = AutomationElement.FromHandle(handle).Current.BoundingRectangle;
                return Anchor.Inspect(new DockTarget(handle, rect, null, null), scale);
            });
            for (int i = 0; i < 6; i++)
            {
                answerBox.Visibility = Visibility.Visible;
                promptBox.Height = 44;
                editor.Margin = new Thickness(40, 4, 76, 4);
                var opened = Inspect();
                if (!opened.QuestionOpen || opened.Composer is not { } row || row.Width < 400 * scale)
                    throw new InvalidOperationException($"Selected reply instead of inline toolbar: {opened.Composer}");
                answerBox.Visibility = Visibility.Collapsed;
                promptBox.Height = 98;
                editor.Margin = new Thickness(12, 14, 12, 44);
                var closed = Inspect();
                if (closed.QuestionOpen || closed.Composer is not { } full || full.Height < 96 * scale)
                    throw new InvalidOperationException($"Normal composer failed to recover: {closed.Composer}");
            }
            Console.WriteLine("OK  Native dual-editor scan and cached composer recovery, 6 cycles");
        }
        finally
        {
            host.Close();
            Application.Current.ShutdownMode = previous;
        }
    }
}
