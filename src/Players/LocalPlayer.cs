using System;
using TwoPixels.BackroomCleaner;
using TwoPixels.Player;
using UnityEngine;

namespace PlayroomsCoop;

// Reads the local player into a PlayerState
internal static class LocalPlayer
{
    private static IntPtr _controller;
    private static ToolBehaviour _tool;
    private static CrouchBehaviour _crouch;
    private static JumpBehaviour _jump;
    private static SlideBehaviour _slide;
    private static float _height;
    private static float _heightAt;
    private static float _movedUpOrDownAt;

    // Avatars copy their tools from these
    public static HandVacuumBehaviour HandVacuum { get; private set; }
    public static ShovelBehaviour Shovel { get; private set; }
    public static FlashlightBehaviour Flashlight { get; private set; }
    public static CarryBehaviour Carry { get; private set; }

    private static bool IsLow => _crouch?.CrouchBehaviourState?.IsCrouching == true || _slide?.SlideBehaviourState?.IsSliding == true;

    // Where the others see this player's face, depends on the model
    public static Vector3 FaceBelow(Vector3 camera)
    {
        var player = PersistentPlayer.Instance;
        var controller = player == null ? null : player.PlayerBehaviourController;
        if (controller == null || controller.Pointer != _controller) return camera;
        var height = PlayerModel.FaceHeight(Plugin.Settings.Model) - (IsLow ? Rig.CrouchDepth : 0f);
        return new Vector3(camera.x, controller.transform.position.y + height, camera.z);
    }

    public static bool TryRead(string name, out PlayerState state)
    {
        state = default;
        var player = PersistentPlayer.Instance;
        if (player == null) return false;
        var controller = player.PlayerBehaviourController;
        if (controller == null || !controller.BehavioursSetup) return false;
        if (controller.Pointer != _controller) FindBehaviours(controller);

        var look = player.CameraInteractTransform != null ? player.CameraInteractTransform : controller.transform;
        var angles = look.eulerAngles;

        state.Time = Time.unscaledTime;
        state.Name = name;
        state.Feet = controller.transform.position; // PersistentPlayer itself doesn't move
        state.Yaw = angles.y;
        state.Pitch = angles.x;
        state.Eyes = look.position.y - state.Feet.y;
        var tool = _tool?.EquippedToolId;
        state.Tool = tool == null || tool == ToolIds.Hands ? "" : tool;
        var carry = Carry?.CarryBehaviourState;
        if (carry != null && carry.IsCarrying)
        {
            state.RightItem = Carryables.KeyOf(carry.RightCarryable);
            state.LeftItem = Carryables.KeyOf(carry.LeftCarryable);
        }

        if (IsLow) state.Flags |= PlayerFlags.Crouching;
        if (_jump?.JumpState?.IsGrounded == false && MovingUpOrDown(state.Feet.y)) state.Flags |= PlayerFlags.Airborne;
        if (Flashlight?.FlashlightBehaviourState?.IsOn == true) state.Flags |= PlayerFlags.FlashlightOn;
        if (HandVacuum?.IsSucking == true || Shovel?.IsSweeping == true) state.Flags |= PlayerFlags.UsingTool;
        var upgraded = Shovel?.ShovelBehaviourData?.UpgradedVisual;
        if (upgraded != null && upgraded.activeSelf) state.Flags |= PlayerFlags.BetterShovel;
        if (SeasonalHideout.Occupied != null) state.Flags |= PlayerFlags.Hiding;
        return true;
    }

    // The game also says "not grounded" at the PC or a board
    private static bool MovingUpOrDown(float height)
    {
        var now = Time.unscaledTime;
        if (Mathf.Abs(height - _height) > 0.2f * (now - _heightAt)) _movedUpOrDownAt = now;
        (_height, _heightAt) = (height, now);
        return now - _movedUpOrDownAt < 0.15f; // there's no movement at the top of a jump
    }

    private static void FindBehaviours(PlayerBehaviourController controller)
    {
        _tool = null; _crouch = null; Carry = null; _jump = null; _slide = null; HandVacuum = null; Shovel = null; Flashlight = null;
        var behaviours = controller.Behaviours;
        for (var i = 0; i < behaviours.Count; i++)
        {
            var b = behaviours[i];
            if (b == null) continue;
            _tool ??= b.TryCast<ToolBehaviour>();
            _crouch ??= b.TryCast<CrouchBehaviour>();
            Carry ??= b.TryCast<CarryBehaviour>();
            _jump ??= b.TryCast<JumpBehaviour>();
            _slide ??= b.TryCast<SlideBehaviour>();
            HandVacuum ??= b.TryCast<HandVacuumBehaviour>();
            Shovel ??= b.TryCast<ShovelBehaviour>();
            Flashlight ??= b.TryCast<FlashlightBehaviour>();
        }

        _controller = controller.Pointer;
    }
}
