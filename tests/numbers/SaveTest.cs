using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// Packs a real save and checks what the guest gets
internal static class SaveTest
{
    private const string TrailingComma = ",\\s*[}\\]]", MissingComma = "\\}\\s*\"", DoubleComma = ",\\s*,";

    public static void Run(string saveFile, string profileFile)
    {
        var save = File.ReadAllBytes(saveFile);
        var profile = File.ReadAllBytes(profileFile);
        var packed = new WorldParcel
        {
            Now = true,
            Era = 7,
            EventId = "xmas2026",
            Mode = 0,
            Save = save,
            Profile = profile,
            Home = new() { ["a"] = 1, ["b"] = -2 },
            Numbers = new() { [Cash] = 104953, [Skill] = 8 },
        }.Pack();
        Console.WriteLine($"   {save.Length / 1024} KB packed to {packed.Length / 1024} KB");

        var parcel = WorldParcel.Unpack(Deliver(packed));
        Check("a parcel arrives intact", parcel.Now && parcel.Era == 7 && parcel.EventId == "xmas2026" && parcel.Home["b"] == -2
            && parcel.Numbers.Count == 2 && parcel.Numbers[Cash] == 104953 && parcel.Numbers[Skill] == 8 && parcel.Profile.SequenceEqual(profile));

        var left = Entries(parcel.Save);
        var removed = Entries(save).Except(left).ToArray();
        Check($"the host's own things are left out: {string.Join(", ", removed)}", removed.Length > 0 && left.Length == Entries(save).Length - removed.Length);
        Check("everything else is unchanged", left.All(x => Body(save, x) == Body(parcel.Save, x)));
        Check("the file is still well-formed", IsWellFormed(parcel.Save));

        foreach (var (place, entry) in new[] { ("first", Entries(save)[0]), ("last", Entries(save)[^1]) })
        {
            var without = WorldParcel.Without(save, new[] { entry });
            Check($"the {place} entry can be removed too", IsWellFormed(without) && Entries(without).SequenceEqual(Entries(save).Where(x => x != entry)));
        }

        Check("a piece out of order is refused", IsRefused(() => new ParcelInbox().Add(100, 50, new byte[10])));
    }

    private static byte[] Deliver(byte[] packed)
    {
        var inbox = new ParcelInbox();
        byte[] whole = null;
        foreach (var piece in packed.Chunk(ParcelInbox.PieceSize).Select((x, i) => (Data: x, From: i * ParcelInbox.PieceSize)))
            whole = inbox.Add(packed.Length, piece.From, piece.Data);
        return whole;
    }

    private static bool IsRefused(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidDataException)
        {
            return true;
        }
    }

    private static string[] Entries(byte[] save) =>
        Regex.Matches(Encoding.UTF8.GetString(save), "\n\t\"([^\"]+)\" : \\{").Select(x => x.Groups[1].Value).ToArray();

    private static string Body(byte[] save, string entry)
    {
        var text = Encoding.UTF8.GetString(save);
        var start = text.IndexOf($"\n\t\"{entry}\" : {{", StringComparison.Ordinal);
        return text[start..text.IndexOf("\n\t}", start, StringComparison.Ordinal)];
    }

    private static bool IsWellFormed(byte[] save)
    {
        var text = Encoding.UTF8.GetString(save);
        if (Regex.IsMatch(text, TrailingComma) || Regex.IsMatch(text, MissingComma) || Regex.IsMatch(text, DoubleComma)) return false;
        var depth = 0;
        bool inText = false, isEscaped = false;
        foreach (var c in text)
        {
            if (inText)
            {
                if (isEscaped) isEscaped = false;
                else if (c == '\\') isEscaped = true;
                else if (c == '"') inText = false;
            }
            else if (c == '"') inText = true;
            else if (c is '{' or '[') depth++;
            else if (c is '}' or ']' && --depth < 0) return false;
        }

        return depth == 0 && !inText;
    }
}
