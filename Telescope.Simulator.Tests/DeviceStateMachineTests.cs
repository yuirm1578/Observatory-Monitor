using Telescope.Simulator.StateMachine;
using Xunit;

namespace Telescope.Simulator.Tests.StateMachine;

public sealed class DeviceStateMachineTests
{
    // ───────── ICD 5.2 명령 전이 ─────────
    [Theory]
    [InlineData(DeviceState.Idle, CommandType.Slew, DeviceState.Slewing)]
    [InlineData(DeviceState.Idle, CommandType.Track, DeviceState.Tracking)]
    [InlineData(DeviceState.Slewing, CommandType.Abort, DeviceState.Idle)]
    [InlineData(DeviceState.Tracking, CommandType.Abort, DeviceState.Idle)]
    public void Decide_returns_ICD_next_state(
        DeviceState current, CommandType command, DeviceState expected)
    {
        var result = DeviceStateMachine.Decide(Snapshot(current), command);

        Assert.Equal(expected, result.NextState);
    }

    // FAULT + RESET: FaultCleared 이고 (인터록 미래치 또는 InterlockCleared) 일 때만 IDLE
    // 인자 순서: (InterlockLatched, FaultCleared, InterlockCleared)
    [Theory]
    [InlineData(false, false, false, DeviceState.Fault)]
    [InlineData(false, false, true, DeviceState.Fault)]
    [InlineData(false, true, false, DeviceState.Idle)]
    [InlineData(false, true, true, DeviceState.Idle)]
    [InlineData(true, false, false, DeviceState.Fault)]
    [InlineData(true, false, true, DeviceState.Fault)]
    [InlineData(true, true, false, DeviceState.Fault)]
    [InlineData(true, true, true, DeviceState.Idle)]
    public void Decide_reset_in_fault_follows_recovery_conditions(
        bool interlockLatched, bool faultCleared, bool interlockCleared, DeviceState expected)
    {
        var snapshot = new DeviceSnapshot(
            State: DeviceState.Fault,
            InterlockLatched: interlockLatched,
            FaultCleared: faultCleared,
            InterlockCleared: interlockCleared);

        var result = DeviceStateMachine.Decide(snapshot, CommandType.Reset);

        Assert.Equal(expected, result.NextState);
    }

    // ───────── ICD 5.2 이벤트 전이 ─────────
    [Theory]
    [InlineData(DeviceState.Slewing, DeviceEvent.SlewArrived, DeviceState.Tracking)]
    [InlineData(DeviceState.Idle, DeviceEvent.InterlockTripped, DeviceState.Idle)]
    [InlineData(DeviceState.Slewing, DeviceEvent.InterlockTripped, DeviceState.Idle)]
    [InlineData(DeviceState.Tracking, DeviceEvent.InterlockTripped, DeviceState.Idle)]
    [InlineData(DeviceState.Fault, DeviceEvent.InterlockTripped, DeviceState.Fault)]
    [InlineData(DeviceState.Idle, DeviceEvent.FaultDetected, DeviceState.Fault)]
    [InlineData(DeviceState.Slewing, DeviceEvent.FaultDetected, DeviceState.Fault)]
    [InlineData(DeviceState.Tracking, DeviceEvent.FaultDetected, DeviceState.Fault)]
    [InlineData(DeviceState.Fault, DeviceEvent.FaultDetected, DeviceState.Fault)]
    public void Apply_returns_ICD_next_state(
        DeviceState current, DeviceEvent evt, DeviceState expected)
    {
        var result = DeviceStateMachine.Apply(Snapshot(current), evt);

        Assert.Equal(expected, result.NextState);
    }

    // ⚠ 가정: SLEWING이 아닐 때의 목표 도착 이벤트는 무시 (ICD에 없으면 이 테스트는 삭제)
    [Theory]
    [InlineData(DeviceState.Idle)]
    [InlineData(DeviceState.Tracking)]
    [InlineData(DeviceState.Fault)]
    public void Apply_slew_arrived_outside_slewing_keeps_state(DeviceState state)
    {
        var result = DeviceStateMachine.Apply(Snapshot(state), DeviceEvent.SlewArrived);

        Assert.Equal(state, result.NextState);
    }

    // ───────── 불변 조건 ─────────

    // 표에 있는 (상태, 명령) 조합. 나머지는 상태를 바꾸지 않아야 한다.
    private static readonly (DeviceState From, CommandType Cmd)[] CommandRowsInTable =
    {
        (DeviceState.Idle,     CommandType.Slew),
        (DeviceState.Idle,     CommandType.Track),
        (DeviceState.Slewing,  CommandType.Abort),
        (DeviceState.Tracking, CommandType.Abort),
        (DeviceState.Fault,    CommandType.Reset),
    };

    public static IEnumerable<object[]> AllStateCommandPairs() =>
        from s in Enum.GetValues<DeviceState>()
        from c in Enum.GetValues<CommandType>()
        select new object[] { s, c };

    public static IEnumerable<object[]> CommandPairsNotInTable() =>
        from s in Enum.GetValues<DeviceState>()
        from c in Enum.GetValues<CommandType>()
        where !CommandRowsInTable.Contains((s, c))
        select new object[] { s, c };

    public static IEnumerable<object[]> AllStateEventPairs() =>
        from s in Enum.GetValues<DeviceState>()
        from e in Enum.GetValues<DeviceEvent>()
        select new object[] { s, e };

    // 완전성 + 순수성: 모든 조합이 예외 없이 처리되고, 같은 입력에는 같은 결과
    [Theory]
    [MemberData(nameof(AllStateCommandPairs))]
    public void Decide_is_total_and_deterministic(DeviceState state, CommandType command)
    {
        var snapshot = Snapshot(state);

        Assert.Equal(
            DeviceStateMachine.Decide(snapshot, command).NextState,
            DeviceStateMachine.Decide(snapshot, command).NextState);
    }

    [Theory]
    [MemberData(nameof(AllStateEventPairs))]
    public void Apply_is_total_and_deterministic(DeviceState state, DeviceEvent evt)
    {
        var snapshot = Snapshot(state);

        Assert.Equal(
            DeviceStateMachine.Apply(snapshot, evt).NextState,
            DeviceStateMachine.Apply(snapshot, evt).NextState);
    }

    // 표에 없는 (상태, 명령) 조합은 상태를 바꾸지 않는다
    [Theory]
    [MemberData(nameof(CommandPairsNotInTable))]
    public void Decide_keeps_state_for_pairs_not_in_ICD_table(DeviceState state, CommandType command)
    {
        var result = DeviceStateMachine.Decide(Snapshot(state), command);

        Assert.Equal(state, result.NextState);
    }

    private static DeviceSnapshot Snapshot(DeviceState state) => new(
        State: state,
        InterlockLatched: false,
        FaultCleared: false,
        InterlockCleared: false);
}