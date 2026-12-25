using System;
using LiteNetLib.Utils;

namespace PlayroomsCoop;

// Connects the host (player 0) and up to three guests. Events come from Poll, on the main thread.
internal interface ITransport : IDisposable
{
    public const int Everyone = -1;
    public const int MaxPlayers = 3;

    bool IsHost { get; }
    bool AnyoneThere { get; }

    // Shown to the player
    string Status { get; }

    event Action<int> Joined;
    event Action<int> Left;
    event Action<int, NetDataReader> Received;

    void Poll();

    // For data that is sent all the time and may get lost. Newer packets replace unsent ones about the same thing.
    void SendLatest(NetDataWriter data, int about, int except = Everyone);

    // Always arrives, and in order
    void SendSure(NetDataWriter data, int only = Everyone, int except = Everyone);

    // Called at the end of each send interval
    void Flush();

    // goodbye is the last packet for the others, or null
    void End(NetDataWriter goodbye, TimeSpan wait);
}
