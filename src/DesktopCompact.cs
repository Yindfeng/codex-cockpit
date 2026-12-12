using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace CodexCockpit;

internal static class DesktopCompact
{
    internal const string Command = "/compact";
    internal const string Unavailable = "请在当前输入框手动输入 /compact";
    internal const string Occupied = "已保留草稿或附件，未填入命令";

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    internal static string? Fill(DockTarget target)
    {
        if (target.Editor is not { } editor || target.ComposerControls is not { } controls ||
            target.Composer is not { } box) return Unavailable;

        bool Current() => GetForegroundWindow() == target.Handle &&
            (target.ChatTitle == null || (!target.ChatTitle.Current.IsOffscreen &&
                target.ChatTitle.Current.Name.Trim() == target.ThreadTitle)) &&
            editor.Current.ClassName.StartsWith("ProseMirror", StringComparison.Ordinal) &&
            !editor.Current.IsOffscreen && editor.Current.BoundingRectangle.IntersectsWith(box);

        if (!Current()) return Unavailable;
        return FillEditor(editor, () => Current() && editor.Current.HasKeyboardFocus,
            () => HasAttachments(controls));
    }

    // Restrict writes to this editor. Never send keystrokes, invoke a menu item or touch the clipboard.
    internal static string? FillEditor(AutomationElement editor, Func<bool> current, Func<bool> hasAttachments)
    {
        if (!editor.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) ||
            pattern is not ValuePattern value || value.Current.IsReadOnly) return Unavailable;
        string Read() => value.Current.Value.TrimEnd('\r', '\n');
        if (Read().Length != 0 || hasAttachments()) return Occupied;
        editor.SetFocus();
        for (int i = 0; i < 8 && !current(); i++) Thread.Sleep(25);
        if (!current()) return Unavailable;
        return FillEmpty(Read, value.SetValue, current, hasAttachments);
    }

    internal static string? FillEmpty(Func<string> read, Action<string> write, Func<bool> current, Func<bool> hasAttachments)
    {
        if (hasAttachments() || read().Length != 0) return Occupied;
        if (!current()) return Unavailable;
        write(Command);
        for (int i = 0; i < 8; i++)
        {
            string text = read();
            if (text == Command) return null;
            if (text.Length != 0 || !current()) break;
            Thread.Sleep(25);
        }
        return Unavailable;
    }

    private static bool HasAttachments(AutomationElement controls)
    {
        foreach (AutomationElement button in controls.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
        {
            string label = button.Current.Name;
            if (button.Current.IsEnabled && (label is "发送" or "发送消息" or "Send" or "Send message" ||
                label.StartsWith("移除") || label.StartsWith("删除附件") ||
                label.StartsWith("Remove ", StringComparison.OrdinalIgnoreCase))) return true;
        }
        return false;
    }
}
