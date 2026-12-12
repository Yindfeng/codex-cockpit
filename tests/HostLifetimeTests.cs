using System;

namespace CodexCockpit;

internal static class HostLifetimeTests
{
    internal static void Run()
    {
        const long start = (long)int.MaxValue + 1_000;
        var host = new HostLifetime(start);
        void Expect(HostState state, int ms, bool exit = false, bool busy = false)
        {
            if (host.ShouldExit(state, start + ms, busy) != exit)
                throw new Exception($"Unexpected lifetime decision at {ms} ms for {state}, busy={busy}");
        }

        Expect(HostState.Closed, 0);
        Expect(HostState.Closed, 24_999);
        if (host.NextCheck(start + 24_999) != 1) throw new Exception("Missed initial window deadline");
        Expect(HostState.Closed, 25_000, exit: true);

        host = new HostLifetime(start);
        Expect(HostState.Closed, 1_000);
        Expect(HostState.Minimized, 24_999);
        Expect(HostState.Minimized, 100_000);
        Expect(HostState.Closed, 101_000);
        Expect(HostState.Closed, 103_499);
        Expect(HostState.Visible, 103_500);
        Expect(HostState.Closed, 110_000);
        Expect(HostState.Minimized, 110_500);
        Expect(HostState.Closed, 113_000);
        Expect(HostState.Closed, 115_500, busy: true);
        Expect(HostState.Closed, 120_000, exit: true);

        host = new HostLifetime(start);
        Expect(HostState.Visible, 0);
        Expect(HostState.Closed, 100);
        Expect(HostState.Closed, 2_599);
        Expect(HostState.Closed, 2_600, exit: true);
        Console.WriteLine("OK  Host startup deadline, minimize, reopen, close and operation guard");
    }
}
