// CommandDecision.cs
namespace Telescope.Simulator.StateMachine;

public sealed record CommandDecision(
    bool Accepted,
    DeviceState NextState,
    IReadOnlyList<DeviceAction> Actions,
    ErrorCode? Error);
