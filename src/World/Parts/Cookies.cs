using System.Collections.Generic;
using System.Linq;
using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using UnityEngine;

namespace PlayroomsCoop;

// Bell cookies. They're real in every game, so they lure everyone's elves.
// Picked up or used up in one, they disappear in all.
internal sealed class Cookies : WorldPart
{
    private readonly Dictionary<int, SeasonalCookieDecoy> _cookies = new();
    private int _next = new System.Random().Next();

    public Cookies(WorldSync world) : base(world) { }

    public override void Open() => _cookies.Clear();

    public override void Close() => _cookies.Clear();

    public override void Restoring() => _cookies.Clear();

    public void OnThrown(SeasonalCookieDecoy cookie, Vector3 velocity)
    {
        if (World.IsApplying) return;
        _cookies[unchecked(++_next)] = cookie;
        var at = cookie.transform;
        var w = World.Begin(WorldMessage.Cookie);
        w.Put(_next);
        w.Put(at.position);
        w.Put(at.rotation);
        w.Put(velocity);
        World.SendToOthers();
    }

    public void OnPickedUp(SeasonalCookieDecoy cookie)
    {
        foreach (var (id, known) in _cookies.ToArray())
            if (known != null && known.Pointer == cookie.Pointer) SendGone(id);
    }

    public override void Send(float now)
    {
        if (_cookies.Count == 0) return;
        foreach (var (id, cookie) in _cookies.ToArray())
            if (cookie == null || cookie._spent) SendGone(id);
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message == WorldMessage.CookieGone)
        {
            if (_cookies.Remove(r.GetInt(), out var gone) && gone != null) Object.Destroy(gone.gameObject);
            return true;
        }

        if (message != WorldMessage.Cookie) return false;
        var (id, position, turn, velocity) = (r.GetInt(), r.GetVector(), r.GetTurn(), r.GetVector());
        var stock = SeasonalDecoyStock.Instance;
        if (stock == null || stock.CookiePrefab == null || !position.IsFinite() || !velocity.IsFinite()) return true;
        var thrown = Object.Instantiate(stock.CookiePrefab.gameObject, stock.transform);
        thrown.transform.SetPositionAndRotation(position, turn);
        var cookie = thrown.GetComponent<SeasonalCookieDecoy>();
        _cookies[id] = cookie;
        World.Apply(() => cookie.Drop(velocity));
        return true;
    }

    private void SendGone(int id)
    {
        _cookies.Remove(id);
        World.Begin(WorldMessage.CookieGone).Put(id);
        World.SendToOthers();
    }
}
