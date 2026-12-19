// DeviceSnapshot.cs
namespace Telescope.Simulator.StateMachine;

/// FaultCleared = TEMP < 0.0, InterlockCleared = HUM < 85 && WIND < 12.0 (불리언 계산은 모델 책임)
public readonly record struct DeviceSnapshot(
    DeviceState State,
    bool InterlockLatched,
    bool FaultCleared,
    bool InterlockCleared);
