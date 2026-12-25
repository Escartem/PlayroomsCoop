using System.Collections.Generic;
using TwoPixels.BackroomCleaner;

namespace PlayroomsCoop;

// The clean room's decorations and candy. They have their own file, so a death doesn't undo them.
internal static class ProfileNumbers
{
    private static readonly Dictionary<NumberKey, int> Known = new();
    private static readonly Dictionary<int, string> Picks = new(); // what a spot can show, by its number

    // Set when something changed, because reading everything is slow
    public static bool IsStale = true;

    public static IReadOnlyDictionary<NumberKey, int> Read()
    {
        if (!IsStale) return Known;
        IsStale = false;
        Known.Clear();
        if (!SeasonalProfile.HasProfile) return Known;

        AddPick("found");
        AddPick("none");
        foreach (var definition in SeasonalDecor.Definitions)
        {
            if (definition == null) continue;
            if (!string.IsNullOrEmpty(definition.CurrencyId))
                Known[new NumberKey(NumberKind.Candy, definition.CurrencyId)] = SeasonalProfile.GetCurrency(definition.CurrencyId);
            if (definition.ShopCatalog == null) continue;
            foreach (var item in definition.ShopCatalog)
            {
                if (item == null || string.IsNullOrEmpty(item.ItemId)) continue;
                AddPick(item.ItemId);
                Known[new NumberKey(NumberKind.Owned, item.ItemId)] = SeasonalProfile.Owns(item.ItemId) ? 1 : 0;
            }
        }

        var layout = SeasonalDecor.Layout;
        if (layout == null) return Known;
        foreach (var slot in layout.Slots)
            if (slot != null && !string.IsNullOrEmpty(slot.SlotId))
                Known[new NumberKey(NumberKind.Pick, slot.SlotId)] = NumberOf(SeasonalProfile.GetPick(slot.SlotId));
        return Known;
    }

    public static void Write(NumberKey key, int value)
    {
        var old = Read().GetValueOrDefault(key);
        if (old == value) return;
        switch (key.Kind)
        {
            case NumberKind.Owned when value > 0:
                SeasonalProfile.Grant(key.Name);
                break;
            case NumberKind.Owned: // bought by a guest, but the host refused
                SeasonalProfile.File.Delete("owned_" + key.Name);
                SeasonalProfile.ForgetOwned();
                SeasonalProfile.OnChanged?.Invoke();
                break;
            case NumberKind.Pick when value == 0:
                SeasonalProfile.SetPick(key.Name, "");
                break;
            case NumberKind.Pick when Picks.TryGetValue(value, out var pick):
                SeasonalProfile.SetPick(key.Name, pick);
                break;
            case NumberKind.Candy when value > old:
                SeasonalProfile.AddCurrency(key.Name, value - old);
                break;
            case NumberKind.Candy:
                SeasonalProfile.TrySpend(key.Name, old - value);
                break;
        }

        Known[key] = value;
        IsStale = false; // it was this change
    }

    private static void AddPick(string pick) => Picks[NumberOf(pick)] = pick;

    // string.GetHashCode is different in every game
    private static int NumberOf(string pick)
    {
        if (string.IsNullOrEmpty(pick)) return 0;
        var hash = 2166136261u;
        foreach (var letter in pick) hash = (hash ^ letter) * 16777619u;
        return (int)(hash >> 1) | 1;
    }
}
