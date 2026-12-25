using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using UnityEngine;

namespace PlayroomsCoop;

// The golden gift at night. Guests wait for the host's and use the same place.
internal sealed class NightGift : WorldPart
{
    private int _day = -1;
    private Vector3 _at;
    private float _turn;

    public NightGift(WorldSync world) : base(world) { }

    public override void Open() => _day = -1;

    public override void Restoring() => _day = -1;

    // Whether the host's gift of this day is there yet
    public bool IsThere(int day) => day == _day;

    public void OnAppeared(SeasonalNightGift gifts, int day)
    {
        if (!World.IsOpen || gifts._gift == null) return;
        if (!World.IsHost)
        {
            gifts._gift.RestOnPile(_at, _turn);
            return;
        }

        var place = gifts._gift.transform;
        (_day, _at, _turn) = (day, place.position, place.eulerAngles.y);
        Write();
        World.SendToOthers();
    }

    public override void Welcome(int guest)
    {
        if (_day < 0) return;
        Write();
        World.SendTo(guest);
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message != WorldMessage.NightGift) return false;
        var (day, at, turn) = (r.GetInt(), r.GetVector(), r.GetFloat());
        if (!at.IsFinite() || !float.IsFinite(turn)) return true;
        (_day, _at, _turn) = (day, at, turn);
        Plugin.Logger.LogInfo($"[gift] the night gift is at {at}");

        var gifts = Object.FindAnyObjectByType<SeasonalNightGift>();
        if (gifts == null) return true;
        if (gifts._gift != null) gifts._gift.RestOnPile(at, turn);
        else gifts._nextAttempt = 0f;
        return true;
    }

    private void Write()
    {
        var w = World.Begin(WorldMessage.NightGift);
        w.Put(_day);
        w.Put(_at);
        w.Put(_turn);
    }
}
