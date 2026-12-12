using System;

namespace CodexCockpit;

internal static class DesktopCompactTests
{
    internal static void Run()
    {
        string text = "";
        int writes = 0;
        string? Fill(bool current = true, bool attachment = false) =>
            DesktopCompact.FillEmpty(() => text, value => { writes++; text = value; },
                () => current, () => attachment);

        if (Fill(current: false) == null || Fill(attachment: true) == null || writes != 0)
            throw new Exception("Focus and attachment guards");
        foreach (var draft in new[] { " ", "草稿", "/compact", "/other" })
        {
            text = draft;
            if (Fill() == null || writes != 0 || text != draft) throw new Exception("Draft changed");
        }
        text = "";
        if (Fill() != null || text != "/compact" || writes != 1 || Fill() == null || writes != 1)
            throw new Exception("Insert the command once, without a newline");
        if (DesktopCompact.FillEmpty(() => "", _ => writes++, () => true, () => false) == null || writes != 2)
            throw new Exception("No automatic retry after an unconfirmed write");
        Console.WriteLine("OK  Draft only, no duplicate, attachment and focus guards");
    }
}
