using System;
using LiteNetLib.Utils;
using UnityEngine;

namespace PlayroomsCoop;

// Reads and writes Unity types in packets
internal static class Packing
{
    public static void Put(this NetDataWriter w, Vector3 v)
    {
        w.Put(v.x);
        w.Put(v.y);
        w.Put(v.z);
    }

    public static Vector3 GetVector(this NetDataReader r) => new(r.GetFloat(), r.GetFloat(), r.GetFloat());

    public static void Put(this NetDataWriter w, Quaternion q)
    {
        w.PutHalf(q.x);
        w.PutHalf(q.y);
        w.PutHalf(q.z);
        w.PutHalf(q.w);
    }

    public static Quaternion GetTurn(this NetDataReader r)
    {
        var (x, y, z, w) = (r.GetHalf(), r.GetHalf(), r.GetHalf(), r.GetHalf());
        var length = Mathf.Sqrt(x * x + y * y + z * z + w * w);
        return length > 0.5f ? new Quaternion(x / length, y / length, z / length, w / length) : Quaternion.identity; // also catches NaN
    }

    // Two bytes, not precise enough for positions
    public static void PutHalf(this NetDataWriter w, float value) => w.Put(BitConverter.HalfToInt16Bits((Half)value));

    public static float GetHalf(this NetDataReader r) => (float)BitConverter.Int16BitsToHalf(r.GetShort());

    public static bool IsFinite(this Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
}
