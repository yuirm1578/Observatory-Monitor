// EventOutcome.cs
namespace Telescope.Simulator.StateMachine;

public sealed record EventOutcome(DeviceState NextState, IReadOnlyList<DeviceAction> Actions);
