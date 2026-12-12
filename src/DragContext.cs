using System;
using System.Windows;

namespace CodexCockpit;

/// <summary>A manually placed bar belongs to one chat and one layout.</summary>
internal sealed class DragContext
{
    private readonly IntPtr _handle;
    private readonly Rect _window;
    private readonly double _scale;
    private Rect? _composer;
    private string? _title;

    internal DragContext(DockTarget target, double scale)
    {
        _handle = target.Handle;
        _window = target.Window;
        _scale = scale;
        _composer = ValidEditor(target.Composer);
        _title = target.ThreadTitle?.Trim();
    }

    private static Rect? ValidEditor(Rect? box) =>
        box is { Width: > 0, Height: > 0 } ? box : null;

    internal bool ShouldRedock(DockTarget current, double scale)
    {
        if (current.Handle != _handle || Math.Abs(scale - _scale) > .01) return true;

        // Always compare with the original bounds so slow resizing cannot drift indefinitely.
        double tolerance = 4 * _scale;
        bool Moved(double a, double b) => Math.Abs(a - b) > tolerance;
        var frame = current.Window;
        if (Moved(frame.Left, _window.Left) || Moved(frame.Top, _window.Top) ||
            Moved(frame.Right, _window.Right) || Moved(frame.Bottom, _window.Bottom)) return true;

        // Window-only snapshots and transient UIA gaps must not erase a known baseline.
        if (current.ThreadTitle?.Trim() is { Length: > 0 } title)
        {
            if (string.IsNullOrEmpty(_title)) _title = title;
            else if (!string.Equals(title, _title, StringComparison.Ordinal)) return true;
        }
        if (ValidEditor(current.Composer) is not { } editor) return false;
        _composer ??= editor;
        // Typing or inserting an attachment can grow the editor vertically.
        return Moved(editor.Left, _composer.Value.Left) || Moved(editor.Right, _composer.Value.Right);
    }
}
