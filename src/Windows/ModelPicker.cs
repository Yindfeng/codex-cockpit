using System;
using System.Threading;
using System.Windows.Automation;

namespace CodexCockpit;

/// <summary>Observe only the model selector inside the current Codex composer.</summary>
internal sealed class ModelPicker(Action<bool> changed) : IDisposable
{
    private readonly object _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private AutomationElement? _composer;
    private bool _started, _stopping;
    private volatile bool _open, _attached;
    internal bool Open => _open;
    internal bool Attached => _attached;

    internal void Track(AutomationElement? composer)
    {
        lock (_gate)
        {
            if (_stopping || ReferenceEquals(composer, _composer)) return;
            _composer = composer;
            _attached = false;
            if (composer == null) _open = false;
            if (!_started)
            {
                // Register and unregister UIA events on the same background MTA thread.
                _started = true;
                new Thread(Watch) { IsBackground = true, Name = "Codex model selector" }.Start();
            }
            _wake.Set();
        }
    }

    internal static bool IsModelLabel(string label)
    {
        foreach (var part in new[] { "模型", "model", "modèle", "モデル", "모델", "модел", "GPT" })
            if (label.Contains(part, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static AutomationElement? Find(AutomationElement composer)
    {
        var condition = new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox));
        foreach (AutomationElement button in composer.FindAll(TreeScope.Descendants, condition))
            if (IsModelLabel(button.Current.Name) && Read(button) != null) return button;
        return null;
    }

    private static bool? Read(AutomationElement button) =>
        button.GetCurrentPropertyValue(ExpandCollapsePattern.ExpandCollapseStateProperty, true) switch
        {
            ExpandCollapseState.Expanded or ExpandCollapseState.PartiallyExpanded => true,
            ExpandCollapseState.Collapsed => false,
            _ => null
        };

    private void OnExpansion(object sender, AutomationPropertyChangedEventArgs args)
    {
        // Re-read the current control instead of trusting a late event from an old editor.
        lock (_gate) { if (!_stopping) _wake.Set(); }
    }

    private void Watch()
    {
        AutomationElement? current = null, button = null;
        AutomationPropertyChangedEventHandler handler = OnExpansion;
        bool listening = false;
        void Detach()
        {
            if (listening && button != null)
                try { Automation.RemoveAutomationPropertyChangedEventHandler(button, handler); }
                catch (Exception) { /* The renderer may already be gone. */ }
            listening = false;
            button = null;
        }

        var delay = Timeout.Infinite;
        var transition = new PickerTransition();
        while (true)
        {
            _wake.WaitOne(delay);
            AutomationElement? root;
            lock (_gate)
            {
                if (_stopping) break;
                root = _composer;
            }
            if (!ReferenceEquals(root, current))
            {
                Detach();
                current = root;
                transition = new PickerTransition();
            }
            if (root == null) { delay = Timeout.Infinite; continue; }
            bool? expanded = null;
            try
            {
                if (button == null && (button = Find(root)) != null)
                {
                    try
                    {
                        Automation.AddAutomationPropertyChangedEventHandler(button, TreeScope.Element, handler,
                            ExpandCollapsePattern.ExpandCollapseStateProperty);
                        listening = true;
                    }
                    catch (Exception) { /* Some providers allow polling only. */ }
                }
                if (button != null) expanded = Read(button);
            }
            catch (Exception) { /* Electron can replace the selector on a model change. */ }
            if (expanded == null) Detach();

            // Bound the fallback work to a single cached property. Re-scan only on detachment.
            bool notify, next;
            lock (_gate)
            {
                if (_stopping) break;
                if (!ReferenceEquals(root, _composer)) continue;
                _attached = expanded.HasValue;
                next = transition.Sample(_open, expanded, Environment.TickCount64);
                notify = next != _open;
                _open = next;
                delay = _open ? 65 : _attached ? 100 : 1200;
            }
            if (notify) changed(next);
        }
        Detach();
        _wake.Dispose();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_stopping) return;
            _stopping = true;
            if (_started) _wake.Set();
            else _wake.Dispose();
        }
    }
}

internal sealed class PickerTransition
{
    private long? _closingSince;

    // Open immediately. Give nested menus and replacement controls time to settle.
    internal bool Sample(bool open, bool? expanded, long now)
    {
        if (expanded == true || !open)
        {
            _closingSince = null;
            return expanded == true;
        }
        _closingSince ??= now;
        return now - _closingSince.Value < (expanded == false ? 100 : 900);
    }
}
