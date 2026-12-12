namespace CodexCockpit;

/// <summary>Use monotonic milliseconds. Window creation may lag behind an app activation.</summary>
internal sealed class HostLifetime(long startedAt)
{
    private long? _deadline = startedAt + 25_000;

    internal bool ShouldExit(HostState state, long now, bool busy)
    {
        if (state != HostState.Closed)
        {
            // A minimized window is still a live host. Any live window cancels a pending exit.
            _deadline = null;
            return false;
        }

        // Brief gaps are normal while a window is being recreated.
        _deadline ??= now + 2_500;
        return !busy && now >= _deadline.Value;
    }

    internal int NextCheck(long now) => _deadline is long due && due > now
        ? (int)System.Math.Min(due - now, 950) : 950;
}
