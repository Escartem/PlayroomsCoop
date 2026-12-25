using LiteNetLib.Utils;

namespace PlayroomsCoop;

// A part of the shared world, only called while this player is in it.
// WorldSync turns off parts that keep failing.
internal abstract class WorldPart
{
    protected readonly WorldSync World;

    protected WorldPart(WorldSync world) => World = world;

    // The world is loaded
    public virtual void Open() { }

    // Every frame
    public virtual void Tick(float now) { }

    // Ten times a second
    public virtual void Send(float now) { }

    // On the host: a guest arrived and only knows the save
    public virtual void Welcome(int guest) { }

    public virtual void PlayerLeft(int player) { }

    // Before the last save is loaded
    public virtual void Restoring() { }

    // After the last save is loaded
    public virtual void Restored() { }

    // The world or connection is gone, maybe the scene too
    public virtual void Close() { }

    // Returns false if the message isn't for this part
    public abstract bool Read(WorldMessage message, int from, NetDataReader r);
}
