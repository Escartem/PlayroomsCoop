using System;
using System.Collections.Generic;
using System.Diagnostics;

// Just enough of Unity and the mod to run Session

namespace UnityEngine
{
    public struct Vector3
    {
        public float x, y, z;

        public Vector3(float x, float y, float z) => (this.x, this.y, this.z) = (x, y, z);

        public override string ToString() => $"({x}, {y}, {z})";
    }

    public class Transform { }

    public class Light { }

    public static class Time
    {
        private static readonly Stopwatch Watch = Stopwatch.StartNew();

        public static float unscaledTime => (float)Watch.Elapsed.TotalSeconds;
    }
}

namespace PlayroomsCoop
{
    using UnityEngine;

    internal static class Plugin
    {
        public static class Logger
        {
            public static void LogInfo(string text) => Console.WriteLine("   " + text);
        }
    }

    internal class RemoteAvatar
    {
        public static readonly List<RemoteAvatar> Alive = new();

        public PlayerState State;
        public float LastUpdate;

        public RemoteAvatar(int id) => Alive.Add(this);

        public Vector3 Position => State.Feet;
        public Ahead Solid => null;
        public Transform Hand => null;
        public Light Light => null;

        public void SetState(PlayerState state) => (State, LastUpdate) = (state, Time.unscaledTime);

        public void Tick(Transform viewer) { }

        public void Destroy() => Alive.Remove(this);

        public static string Describe(PlayerState s) => $"{s.Name} tool={s.Tool} carrying={s.RightItem} flags={s.Flags}";
    }
}
