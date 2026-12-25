namespace PlayroomsCoop;

// Texts of the windows and the panel
internal static class MenuText
{
    public const string NoRelay = "Rooms need the relay's address in\nBepInEx\\plugins\\PlayroomsCoop\\relay.txt";

    public static string Look => Plugin.Settings.Model.Length > 0 ? Plugin.Settings.Model : "capsule";

    // Code, players and what they're waiting for
    public static string Room(CoopNet net)
    {
        var text = net.RoomCode is { } code ? $"Room <b><size=140%>{code}</size></b>" : net.Status;
        text += net.Players.Length > 0 ? $"\nWith {net.Players}" : "\nNobody else is here yet";
        if (net.World.Length > 0) text += "\n" + net.World;
        if (net.Notice is { } notice) text += "\n" + notice;
        return text;
    }
}
