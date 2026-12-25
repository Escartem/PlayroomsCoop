using TwoPixels.Ball;
using TwoPixels.Player;
using TwoPixels.Services.InputService;
using UnityEngine;

namespace PlayroomsCoop;

internal enum MachineKind : byte { Robot, Vacuum, Station }

// A machine that can be carried: robot, portable vacuum or charging station
internal sealed class Machine
{
    public readonly MachineKind Kind;
    public readonly int Index;
    public readonly Transform At;
    public readonly RobotVacuum Robot;
    public readonly VacuumDevice Vacuum;
    public readonly RobotStation Station;

    private Machine(MachineKind kind, int index, Component of) => (Kind, Index, At) = (kind, index, of.transform);

    public Machine(RobotVacuum robot) : this(MachineKind.Robot, robot.FleetIndex, robot) => Robot = robot;
    public Machine(VacuumDevice vacuum) : this(MachineKind.Vacuum, vacuum.DeviceIndex, vacuum) => Vacuum = vacuum;
    public Machine(RobotStation station) : this(MachineKind.Station, station.FleetIndex, station) => Station = station;

    public (MachineKind, int) Key => (Kind, Index);
    public bool IsThere => At != null;
    public bool IsCarried => Robot?.IsCarried ?? Vacuum?.IsCarried ?? Station.IsCarried;
    public bool IsPlacing => Robot?.IsPlacing ?? Vacuum?.IsPlacing ?? Station.IsPlacing;
    public bool IsOwned => Robot?.IsGranted ?? Vacuum?.IsGranted ?? Station.IsUnlocked;
    public Rigidbody Body => Robot != null ? Robot.body : Vacuum != null ? Vacuum.deviceRigidbody : null;
    private CarryPlacement Placement => Robot?.Placement ?? Vacuum?.Placement ?? Station.Placement;

    public void StartCarry(Transform hand)
    {
        var placement = Placement;
        if (placement != null) placement.RememberOrigin(); // goes back there if they leave with it
        Robot?.StartCarry(hand, CarryHand.Right);
        Vacuum?.StartCarry(hand, CarryHand.Right);
        Station?.StartCarry(hand, CarryHand.Right);
        Robot?.HideCarryPrompt();
        Vacuum?.HideCarryPrompt();
        Station?.HideCarryPrompt();
    }

    public void Place(Pose pose)
    {
        Robot?.Place(pose);
        Vacuum?.Place(pose);
        Station?.Place(pose);
    }

    public void Drop(Pose from, Vector3 velocity)
    {
        if (Station != null)
        {
            Station.ReturnToOrigin(true); // same as dropping it
            return;
        }

        At.SetPositionAndRotation(from.position, from.rotation);
        Robot?.Drop(velocity);
        Vacuum?.Drop(velocity);
    }

    public void ReturnToOrigin()
    {
        Robot?.ReturnToOrigin(true);
        Vacuum?.ReturnToOrigin(true);
        Station?.ReturnToOrigin(true);
    }

    public void ForceRelease()
    {
        Robot?.ForceRelease();
        Vacuum?.ForceRelease();
        Station?.ForceRelease();
    }

    public void MoveTo(Vector3 position, Quaternion turn)
    {
        if (Station == null) At.SetPositionAndRotation(position, turn);
        else if ((At.position - position).sqrMagnitude > 1e-6f || Quaternion.Angle(At.rotation, turn) > 0.1f) Station.WritePose(position, turn);
    }

    public static (MachineKind, int)? KeyOf(Component part)
    {
        var robot = part.TryCast<RobotVacuum>() ?? part.GetComponent<RobotVacuum>();
        if (robot != null) return robot.IsGuest ? null : (MachineKind.Robot, robot.FleetIndex);
        var vacuum = part.TryCast<VacuumDevice>() ?? part.GetComponent<VacuumDevice>();
        if (vacuum != null) return (MachineKind.Vacuum, vacuum.DeviceIndex);
        var station = part.TryCast<RobotStation>() ?? part.GetComponent<RobotStation>();
        return station == null || station.IsFixed ? null : (MachineKind.Station, station.FleetIndex);
    }
}
