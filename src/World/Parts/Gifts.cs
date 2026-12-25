using System.Collections.Generic;
using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using UnityEngine;

namespace PlayroomsCoop;

// Gifts from the roof. The numbers say there is one, this makes it fall for guests too.
internal sealed class Gifts : WorldPart
{
    private const float WaitForGift = 3f; // its number may arrive later

    private readonly List<(string Name, Vector3 From, Vector3 Floor, float Yaw, float Until)> _falling = new();
    private SeasonalGiftDrops _drops;

    public Gifts(WorldSync world) : base(world) { }

    public override void Open() => _falling.Clear();

    public override void Restoring() => _falling.Clear();

    public void OnDropped(SeasonalGiftBox gift, Vector3 from, Vector3 floor, float yaw)
    {
        if (!World.IsOpen || World.IsApplying || !World.IsHost) return;
        var w = World.Begin(WorldMessage.GiftDrop);
        w.Put(gift.name);
        w.Put(from);
        w.Put(floor);
        w.Put(yaw);
        World.SendToOthers();
    }

    // Only the game of whoever opened it spills the candy, or everyone would get it once
    public bool MaySpill(bool opening) => opening || (World.IsHost ? !World.IsWriting : !WorldCopy.IsCopy);

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message != WorldMessage.GiftDrop) return false;
        _falling.Add((r.GetString(), r.GetVector(), r.GetVector(), r.GetFloat(), Time.unscaledTime + WaitForGift));
        return true;
    }

    public override void Tick(float now)
    {
        if (_falling.Count == 0) return;
        if (_drops == null) _drops = Object.FindAnyObjectByType<SeasonalGiftDrops>();
        var holder = _drops == null ? null : _drops._holder;
        for (var i = _falling.Count - 1; i >= 0; i--)
        {
            var (name, from, floor, yaw, until) = _falling[i];
            var gift = Find(holder, name);
            if (gift == null && now < until) continue;
            _falling.RemoveAt(i);
            if (gift != null) World.Apply(() => gift.Drop(from, floor, yaw));
        }
    }

    // The newest with that name, an opened one may still be there
    private static SeasonalGiftBox Find(Transform holder, string name)
    {
        for (var i = holder == null ? -1 : holder.childCount - 1; i >= 0; i--)
        {
            var place = holder.GetChild(i);
            var gift = place.name == name ? place.GetComponent<SeasonalGiftBox>() : null;
            if (gift != null && !gift._removed && !gift.IsOpened) return gift;
        }

        return null;
    }
}
