using System.Collections.Generic;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// Cases that random games rarely get into
internal static class RulesTest
{
    private static readonly NumberKey Extra = new(NumberKind.Statistic, "only here");

    public static void Run()
    {
        UnansweredChanges();
        Differences();
        UnnoticedChanges();
        SpendingTheSameMoney();
        ChangesWhileLoading();
        DeathWhileLoading();
        BuyingDecorations();
    }

    private static void UnansweredChanges()
    {
        const float limit = 10f;
        var guest = Load(new() { [Cash] = 100 });
        guest.Changed(Cash, 160, true, 1f);
        guest.Changed(Cash, 170, true, 8f);
        Check("a change is kept while the host may still answer", guest.GiveUp(5f, limit).Count == 0 && guest.Value(Cash) == 170);
        var back = guest.GiveUp(12f, limit);
        Check("one that was never answered is taken back, a newer one stays", back.Count == 1 && back[0] == (Cash, 110) && guest.Value(Cash) == 110);
        guest.FromHost(0, 2, new List<(NumberKey, int)> { (Cash, 110) }, false);
        Check("an answered one isn't taken back", guest.GiveUp(99f, limit).Count == 0 && guest.Value(Cash) == 110);
    }

    private static void Differences()
    {
        var guest = Load(new() { [Cash] = 110, [Skill] = 1 });
        var wrong = guest.Differences(new Dictionary<NumberKey, int> { [Cash] = 125, [Extra] = 4 });
        Check("differences from the host are found, also numbers that only one of them has",
            wrong.Count == 3 && wrong.Contains((Cash, 110)) && wrong.Contains((Extra, 0)) && wrong.Contains((Skill, 1)));
        guest.Changed(Cash, 130, true, 100f);
        Check("a change on its way to the host is no difference", guest.Differences(new Dictionary<NumberKey, int> { [Cash] = 130, [Skill] = 1 }).Count == 0);
        guest.FromHost(1, 0, new List<(NumberKey, int)> { (Cash, 5) }, true);
        Check("nothing is compared while only one of them went back after a death", guest.Differences(new Dictionary<NumberKey, int> { [Cash] = 130 }).Count == 0);
    }

    private static void UnnoticedChanges()
    {
        var host = new HostNumbers();
        host.Reset(new Dictionary<NumberKey, int> { [Cash] = 1 });
        host.Check(new Dictionary<NumberKey, int> { [Cash] = 3, [Extra] = 2 });
        Check("the host finds changes that raised no event", host.TakeChanged().Count == 2 && host.All[Cash] == 3);
    }

    private static void SpendingTheSameMoney()
    {
        var host = new HostNumbers();
        host.Reset(new Dictionary<NumberKey, int> { [Cash] = 100 });
        host.Changed(Cash, 20);
        var write = host.FromPlayer(1, new NumberChange(1, 0, Cash, true, -80));
        Check("two players spending the same money end at 0, not below", write?.Value == 0);
    }

    private static void ChangesWhileLoading()
    {
        var guest = new GuestNumbers();
        guest.Expect(3);
        guest.FromHost(3, 0, new List<(NumberKey, int)> { (Cash, 70) }, false);
        var write = guest.Loaded(3, new Dictionary<NumberKey, int> { [Cash] = 50 });
        Check("numbers that arrive while loading replace those in the file", write.Count == 1 && guest.Value(Cash) == 70);
    }

    private static void DeathWhileLoading()
    {
        var guest = new GuestNumbers();
        guest.Expect(0);
        guest.FromHost(1, 0, new List<(NumberKey, int)> { (Cash, 9) }, true);
        var write = guest.Loaded(0, new Dictionary<NumberKey, int> { [Cash] = 50 });
        Check("a guest notices that the host died while it was loading", write.Count == 0 && guest.HostEra > guest.Era);
        write = guest.Restored(new Dictionary<NumberKey, int> { [Cash] = 8 });
        Check("and has the host's numbers after going back", guest.Era == 1 && guest.Value(Cash) == 9 && write.Count == 1);
    }

    private static void BuyingDecorations()
    {
        var (candy, tree, wall) = (new NumberKey(NumberKind.Candy, "candy"), new NumberKey(NumberKind.Owned, "tree"), new NumberKey(NumberKind.Pick, "wall"));
        var start = new Dictionary<NumberKey, int> { [candy] = 50, [tree] = 0, [wall] = 0 };
        var host = new HostNumbers();
        host.Reset(start);
        var guest = Load(new(start));
        host.Changed(candy, 80); // earned meanwhile
        foreach (var change in new[] { guest.Changed(candy, 20, true), guest.Changed(tree, 1, false), guest.Changed(wall, 77, false) })
            host.FromPlayer(1, change.Value);
        Check("a guest's decoration is paid with the host's candy, and hangs in the host's game",
            host.All[candy] == 50 && host.All[tree] == 1 && host.All[wall] == 77);
        host.FromPlayer(1, new NumberChange(9, 0, candy, true, -80));
        Check("candy doesn't go below 0", host.All[candy] == 0);
    }

    private static GuestNumbers Load(Dictionary<NumberKey, int> numbers)
    {
        var guest = new GuestNumbers();
        guest.Expect(0);
        guest.Loaded(0, numbers);
        return guest;
    }
}
