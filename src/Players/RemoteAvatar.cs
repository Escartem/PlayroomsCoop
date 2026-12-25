using System;
using TMPro;
using TwoPixels.Player;
using UnityEngine;

namespace PlayroomsCoop;

// Another player: model or capsule, held items and a label
internal sealed class RemoteAvatar
{
    private const float Height = 1.8f;
    private const float CrouchHeight = 1.1f;
    private const float RetryItem = 2f;
    private const float Teleport = 3f;
    private const float LitAhead = 4f; // where their flashlight and line of sight meet

    private readonly int _id;
    private readonly GameObject _root;
    private readonly GameObject _body; // everything but the label
    private readonly TextMeshPro _label;
    private readonly HeldFlashlight _flashlight;
    private readonly Slot _toolSlot = new(), _rightSlot = new(), _leftSlot = new();
    private readonly Track<PlayerState> _track = new(Between);
    private readonly PlaybackClock _clock = new();
    private readonly Ahead _ahead = new();
    private ModelBody _model;
    private Transform _capsule; // instead of a model
    private string _modelName;
    private Vector3 _nozzle; // from the vacuum's grip

    public float LastUpdate { get; private set; }
    public Vector3 Position => _root.transform.position;

    // Where collected balls go: the hands or the vacuum's nozzle
    public Transform Hand { get; }

    // Null while it's off
    public Light Light => _flashlight.Light;

    // Their line of sight. The flashlight is in their hand, so its beam is a bit off.
    public (Vector3 From, Vector3 Way) Sight { get; private set; }

    // Null in a hideout
    public Ahead Solid => _body.activeInHierarchy ? _ahead : null;

    private sealed class Slot
    {
        public string Key = "";
        public HeldItem Item;
        public float RetryAt;
    }

    public RemoteAvatar(int id)
    {
        _id = id;
        _root = new GameObject($"CoopPlayer_{id}");
        UnityEngine.Object.DontDestroyOnLoad(_root);
        _body = new GameObject("Body");
        _body.transform.SetParent(_root.transform, false);

        Hand = new GameObject("Hand").transform;
        Hand.SetParent(_body.transform, false);

        _flashlight = new HeldFlashlight(_body.transform);

        _label = Look.Label(_root.transform, 1.6f);
        _root.SetActive(false);
    }

    public void SetState(PlayerState state)
    {
        var now = Time.unscaledTime;
        LastUpdate = now;
        if (_clock.Hear(state.Time, now)) _track.Clear();
        _track.Add(state.Time, state);
    }

    public void Tick(Transform viewer)
    {
        if (_track.IsEmpty) return;
        if (!_root.activeSelf) _root.SetActive(true);
        var s = _track.At(_clock.Show(Time.unscaledTime));
        _root.transform.position = s.Feet;
        _ahead.Show(s.Feet.ToNumerics(), Time.unscaledDeltaTime);
        Sight = (s.Feet + Vector3.up * s.Eyes, Quaternion.Euler(s.Pitch, s.Yaw, 0f) * Vector3.forward);
        SetHiding(s);
        SetModel(s.Model);

        var crouching = s.Has(PlayerFlags.Crouching);
        var height = crouching ? CrouchHeight : Height;
        if (_model != null)
        {
            Pose(s);
        }
        else
        {
            _root.transform.rotation = Quaternion.Euler(0f, s.Yaw, 0f);
            _capsule.localScale = new Vector3(0.6f, height / 2f, 0.6f); // Unity capsules are 2 units tall
            _capsule.localPosition = new Vector3(0f, height / 2f, 0f);
            Hand.localPosition = new Vector3(0f, height * 0.65f, 0.3f);
        }

        if (_label == null) return;
        _label.text = Plugin.Settings.ShowActions ? Describe(s) : s.Name;
        var top = _model != null ? _model.Rig.Point("Head").Y + _model.HeadHeight : height;
        _label.transform.localPosition = new Vector3(0f, top + 0.08f, 0f);
        if (viewer != null) _label.transform.rotation = viewer.rotation;
    }

    private void SetModel(string name)
    {
        if (_modelName == name) return;
        _modelName = name;
        _model?.Destroy();
        if (_capsule != null) UnityEngine.Object.Destroy(_capsule.gameObject);
        (_model, _capsule) = (null, null);
        var model = PlayerModel.Get(name);
        if (model != null) _model = new ModelBody(model, _body.transform);
        else _capsule = Look.Part(PrimitiveType.Capsule, _body.transform, Look.NewMaterial(Color.HSVToRGB(_id * 0.27f % 1f, 0.7f, 0.9f))).transform;
    }

    // Hides the model in hideouts, it would stick out
    private void SetHiding(in PlayerState s)
    {
        var hiding = s.Has(PlayerFlags.Hiding);
        if (hiding != _body.activeSelf) return;
        _body.SetActive(!hiding);
        if (hiding) Hideouts.Enter(_id, s.Name, s.Feet);
        else Hideouts.Leave(_id);
    }

    private void Pose(in PlayerState s)
    {
        var rig = _model.Rig;
        var pitch = Mathf.DeltaAngle(0f, s.Pitch);
        var inUse = s.Has(PlayerFlags.UsingTool);
        var lower = Mathf.Min(0f, rig.HipOffset.Y);
        var now = Time.unscaledTime;

        // Carried objects hide the tool, like in first person
        bool right = s.RightItem.Length > 0, left = s.LeftItem.Length > 0;
        Fill(_rightSlot, s.RightItem, CopyCarried);
        Fill(_leftSlot, s.LeftItem, CopyCarried);
        Fill(_toolSlot, right || left ? "" : ToolKey(s), CopyTool);

        var input = new RigInput
        {
            Position = s.Feet.ToNumerics(),
            LookYaw = s.Yaw,
            LookPitch = pitch,
            Crouching = s.Has(PlayerFlags.Crouching),
            Airborne = s.Has(PlayerFlags.Airborne),
        };
        var toolKind = s.Tool == ToolIds.Shovel ? GripKind.Broom : s.Tool == ToolIds.HandVacuum ? GripKind.HandVacuum : GripKind.None;
        if (right && left)
        {
            input.RightHand = Hold(_rightSlot, GripKind.RightHand, pitch, inUse, now, lower).Right;
            input.LeftHand = Hold(_leftSlot, GripKind.LeftHand, pitch, inUse, now, lower).Left;
        }
        else if (right || left)
        {
            var grip = Hold(right ? _rightSlot : _leftSlot, GripKind.BothHands, pitch, inUse, now, lower);
            (input.RightHand, input.LeftHand) = (grip.Right, grip.Left);
        }
        else if (_toolSlot.Item != null)
        {
            var grip = Hold(_toolSlot, toolKind, pitch, inUse, now, lower);
            (input.RightHand, input.LeftHand) = (grip.Right, grip.Left);
        }

        Hand.localPosition = toolKind == GripKind.HandVacuum && _toolSlot.Item != null
            ? _toolSlot.Item.Root.transform.localPosition + _toolSlot.Item.Root.transform.localRotation * _nozzle
            : new Vector3(0f, 1.15f + lower, 0.3f);

        var lit = s.Has(PlayerFlags.FlashlightOn);
        var flashlight = lit || s.Tool == ToolIds.Flashlight;
        var free = !input.LeftHand.HasValue; // with both hands full, the light comes from the chest
        var beam = Grip.Flashlight(pitch, lower);
        if (flashlight && free) input.LeftHand = beam;

        _model.Update(Time.unscaledDeltaTime, input);
        _root.transform.rotation = Quaternion.Euler(0f, rig.BodyYaw, 0f);
        var from = free ? beam.ToUnity() : new Vector3(0f, 1.25f + lower, 0.12f);
        var aim = Quaternion.Inverse(_root.transform.rotation) * (Sight.From + Sight.Way * LitAhead - s.Feet) - from;
        _flashlight.Set(flashlight, lit, free, from, Quaternion.LookRotation(aim));
    }

    private static Grip Hold(Slot slot, GripKind kind, float pitch, bool inUse, float time, float lower)
    {
        var size = slot.Item?.HalfSize ?? new Vector3(0.15f, 0.1f, 0.15f);
        var grip = Grip.For(kind, pitch, inUse, time, size.ToNumerics(), lower);
        if (slot.Item != null)
        {
            slot.Item.Root.transform.localPosition = grip.Position.ToUnity();
            slot.Item.Root.transform.localRotation = grip.Rotation.ToUnity();
        }

        return grip;
    }

    private void Fill(Slot slot, string key, Func<string, HeldItem> make)
    {
        if (slot.Key != key)
        {
            slot.Item?.Destroy();
            (slot.Item, slot.Key, slot.RetryAt) = (null, key, 0f);
        }

        if (key.Length == 0 || slot.Item != null || Time.unscaledTime < slot.RetryAt) return;
        slot.RetryAt = Time.unscaledTime + RetryItem;
        try
        {
            slot.Item = make(key);
        }
        catch (Exception e)
        {
            slot.RetryAt = float.PositiveInfinity;
            Plugin.Logger.LogWarning($"[item] can't copy {key}: {e}");
            return;
        }

        if (slot.Item == null && LogLimit.Allows($"no copy of {key}")) Plugin.Logger.LogWarning($"[item] can't find {key} here");
    }

    private static string ToolKey(in PlayerState s) =>
        s.Tool == ToolIds.Shovel ? s.Has(PlayerFlags.BetterShovel) ? "shovel+" : "shovel"
        : s.Tool == ToolIds.HandVacuum ? "handvacuum" : "";

    private HeldItem CopyTool(string key)
    {
        if (key == "handvacuum")
        {
            var vacuum = LocalPlayer.HandVacuum?.HandVacuumBehaviourData;
            var (visual, nozzle) = (vacuum?.ToolVisualTransform, vacuum?.Nozzle);
            if (visual == null) return null;
            _nozzle = nozzle == null ? Vector3.zero : Quaternion.Inverse(visual.rotation) * (nozzle.position - visual.position);
            return HeldItem.Copy(visual, visual, _body.transform, false);
        }

        var data = LocalPlayer.Shovel?.ShovelBehaviourData;
        var origin = data?.ToolVisualTransform;
        var shown = key == "shovel+" ? data?.UpgradedVisual : data?.BasicVisual;
        return origin == null || shown == null ? null : HeldItem.Copy(origin, shown.transform, _body.transform, false);
    }

    private HeldItem CopyCarried(string key)
    {
        var source = Carryables.Find(key);
        return source == null ? null : HeldItem.Copy(source, source, _body.transform, true, Carryables.OnTop(key));
    }

    private static PlayerState Between(PlayerState a, PlayerState b, float t)
    {
        if ((b.Feet - a.Feet).sqrMagnitude > Teleport * Teleport) return b;
        a.Feet = Vector3.Lerp(a.Feet, b.Feet, t);
        a.Yaw = Mathf.LerpAngle(a.Yaw, b.Yaw, t);
        a.Pitch = Mathf.LerpAngle(a.Pitch, b.Pitch, t);
        a.Eyes = Mathf.Lerp(a.Eyes, b.Eyes, t);
        return a;
    }

    public void Destroy()
    {
        Hideouts.Leave(_id);
        UnityEngine.Object.Destroy(_root);
    }

    public static string Describe(PlayerState s)
    {
        var text = s.Name;
        if (s.Has(PlayerFlags.Hiding)) return $"{text}\nhiding";
        if (s.Tool.Length > 0) text += $"\n{s.Tool}{(s.Has(PlayerFlags.UsingTool) ? " (in use)" : "")}";
        if (s.RightItem.Length > 0) text += $"\ncarrying {Carryables.Describe(s.RightItem)}";
        if (s.LeftItem.Length > 0) text += $"\ncarrying {Carryables.Describe(s.LeftItem)}";
        return text;
    }
}
