using UnityEngine;
using Numerics = System.Numerics;

namespace PlayroomsCoop;

internal static class NumericsExtensions
{
    public static Vector3 ToUnity(this Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
    public static Quaternion ToUnity(this Numerics.Quaternion q) => new(q.X, q.Y, q.Z, q.W);
    public static Numerics.Vector3 ToNumerics(this Vector3 v) => new(v.x, v.y, v.z);
    public static Numerics.Quaternion ToNumerics(this Quaternion q) => new(q.x, q.y, q.z, q.w);
}
