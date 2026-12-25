using System;
using System.Collections.Generic;
using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using UnityEngine;

namespace PlayroomsCoop;

// Walking gingerbreads. The closest player's game decides where they go, the others follow.
internal sealed class Gingerbreads : WorldPart
{
    private const float FindInterval = 5f; // the ones from gifts appear later
    private const float LookInterval = 1f, RepeatInterval = 5f;
    private const float Tolerance = 0.3f;

    private readonly Dictionary<int, SeasonalGingerbread> _figures = new();
    private readonly Dictionary<IntPtr, int> _numbers = new(); // by walker
    private readonly Dictionary<int, (Vector3 At, float Time)> _told = new();
    private float _nextFind, _nextLook;

    public Gingerbreads(WorldSync world) : base(world) { }

    public override void Open() => Forget();

    public override void Close() => Forget();

    public override void Restored() => Forget();

    // Whether this game decides where it walks
    public bool MayWalk(SeasonalGingerbreadWalker walker) =>
        !World.HasCompany || World.IsApplying || !_numbers.ContainsKey(walker.Pointer) || World.IsNearest(walker.transform.position);

    public void OnWalking(SeasonalGingerbreadWalker walker, int point, float speed)
    {
        if (!World.HasCompany || World.IsApplying || !walker._moving || !_numbers.TryGetValue(walker.Pointer, out var number)) return;
        Send(number, walker._from, point, speed);
    }

    public override void Send(float now)
    {
        if (now >= _nextFind) Find(now);
        if (now < _nextLook || !World.HasCompany) return;
        _nextLook = now + LookInterval;
        var viewer = World.Viewer;
        if (viewer == null) return;
        foreach (var (number, figure) in _figures)
        {
            if (!IsThere(figure)) continue;
            var walker = figure.Walker;
            var place = walker.transform;
            if (walker._moving || walker._flying || Vector3.Distance(viewer.position, place.position) > walker.activeRadius) continue;
            if (!World.IsNearest(place.position)) continue;
            var told = _told.TryGetValue(number, out var last) && now - last.Time < RepeatInterval && Vector3.Distance(last.At, place.localPosition) < Tolerance;
            if (told) continue;
            _told[number] = (place.localPosition, now);
            Send(number, place.localPosition, walker.Current, 0f);
        }
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message != WorldMessage.Gingerbread) return false;
        var (number, at, point, speed) = ((int)r.GetByte(), r.GetVector(), (int)r.GetShort(), r.GetFloat());
        if (!at.IsFinite() || !float.IsFinite(speed)) return true;
        if (!_figures.TryGetValue(number, out var figure) || !IsThere(figure)) return true;
        var walker = figure.Walker;
        if (walker._flying || point < 0 || point >= walker.PointCount) return true;
        var isWalking = speed > 0f;
        if (!isWalking && walker._moving && walker._target == point) return true; // almost there

        var place = walker.transform;
        if (Vector3.Distance(place.localPosition, at) > Tolerance)
        {
            walker._moving = false;
            place.localPosition = at;
            walker._target = point;
            if (!isWalking) GingerbreadAnim.SetSpeed(walker.Animator, 0f);
            walker.ClaimHere();
        }

        if (isWalking) World.Apply(() => walker.Begin(point, speed));
        return true;
    }

    private void Send(int number, Vector3 at, int point, float speed)
    {
        var w = World.Begin(WorldMessage.Gingerbread);
        w.Put((byte)number);
        w.Put(at);
        w.Put((short)point);
        w.Put(speed);
        World.SendToOthers();
    }

    private void Find(float now)
    {
        _nextFind = now + FindInterval;
        _figures.Clear();
        _numbers.Clear();
        foreach (var figure in UnityEngine.Object.FindObjectsByType<SeasonalGingerbread>(FindObjectsInactive.Include))
        {
            if (figure.Role == SeasonalGingerbreadRole.Display || figure.Walker == null) continue;
            _figures[figure.Number] = figure;
            _numbers[figure.Walker.Pointer] = figure.Number;
        }
    }

    private static bool IsThere(SeasonalGingerbread figure) =>
        figure != null && !figure.IsBusy && figure.gameObject.activeInHierarchy && !figure.IsFound && figure.Walker != null;

    private void Forget()
    {
        _figures.Clear();
        _numbers.Clear();
        _told.Clear();
        _nextFind = _nextLook = 0f;
    }
}
