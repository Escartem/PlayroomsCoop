using System;

namespace PlayroomsCoop;

// Owned, Pick and Candy are for the clean room, see ProfileNumbers
internal enum NumberKind : byte { Statistic, Currency, Skill, Owned, Pick, Candy }

internal readonly record struct NumberKey(NumberKind Kind, string Name);

// A guest's change. Era counts how often the last save was loaded.
internal readonly record struct NumberChange(int Sequence, int Era, NumberKey Key, bool Add, int Amount)
{
    public int On(int value)
    {
        var result = Add ? value + Amount : Amount;
        return Key.Kind is NumberKind.Currency or NumberKind.Candy ? Math.Max(0, result) : result;
    }
}
