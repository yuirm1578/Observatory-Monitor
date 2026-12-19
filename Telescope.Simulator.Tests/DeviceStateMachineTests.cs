using Telescope.Simulator.StateMachine;
using Xunit;

namespace Telescope.Simulator.Tests.StateMachine;

// 근거 표기: "ICD x.y" = PROTOCOL.md v0.2 절 번호, "결정 #n" = docs/m2-icd-notes.md 3장 번호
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

    // 수락된 명령의 Actions (ICD 5.2, 메모 2장 표)
    [Theory]
    [InlineData(DeviceState.Idle, CommandType.Slew, DeviceAction.StartSlew)]
    [InlineData(DeviceState.Idle, CommandType.Track, DeviceAction.StartTracking)]
    [InlineData(DeviceState.Slewing, CommandType.Abort, DeviceAction.StopMotion)]
    [InlineData(DeviceState.Tracking, CommandType.Abort, DeviceAction.StopMotion)]
    public void Decide_accepted_command_returns_its_action(
        DeviceState current, CommandType command, DeviceAction expected)
    {
        var result = DeviceStateMachine.Decide(Snapshot(current), command);

        Assert.True(result.Accepted);
        Assert.Null(result.Error);
        Assert.Equal(new[] { expected }, result.Actions.ToArray());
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

    // ───────── RESET 원자성 (ICD 5.2 부기, 메모 4장 "RESET 원자성 테스트 4건") ─────────

    // 거부되면 NOT_CLEARED이고 어느 것도 해제하지 않는다 (Actions 없음)
    // 인자 순서: (InterlockLatched, FaultCleared, InterlockCleared)
    [Theory]
    [InlineData(false, false, false)] // FAULT만 활성, 미회복
    [InlineData(false, false, true)]  // FAULT만 활성, 미회복 (InterlockCleared는 무관)
    [InlineData(true, false, false)]  // 둘 다 활성, 둘 다 미회복
    [InlineData(true, false, true)]   // 둘 다 활성, 인터록만 회복
    [InlineData(true, true, false)]   // 둘 다 활성, FAULT만 회복
    public void Decide_reset_in_fault_rejected_is_atomic(
        bool interlockLatched, bool faultCleared, bool interlockCleared)
    {
        var snapshot = new DeviceSnapshot(
            State: DeviceState.Fault,
            InterlockLatched: interlockLatched,
            FaultCleared: faultCleared,
            InterlockCleared: interlockCleared);

        var result = DeviceStateMachine.Decide(snapshot, CommandType.Reset);

        Assert.False(result.Accepted);
        Assert.Equal(DeviceState.Fault, result.NextState);
        Assert.Equal(ErrorCode.NotCleared, result.Error);
        Assert.Empty(result.Actions);
    }

    // FAULT만 활성이고 회복됨: FAULT만 해제, 인터록 관련 Action은 없다
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decide_reset_in_fault_without_interlock_clears_fault_only(bool interlockCleared)
    {
        var snapshot = Snapshot(DeviceState.Fault, faultCleared: true, interlockCleared: interlockCleared);

        var result = DeviceStateMachine.Decide(snapshot, CommandType.Reset);

        Assert.True(result.Accepted);
        Assert.Null(result.Error);
        Assert.Equal(new[] { DeviceAction.ClearFault }, result.Actions.ToArray());
    }

    // 둘 다 활성이고 둘 다 회복됨: 함께 해제 + EVT,INTERLOCK,CLEARED (ICD 5.2 부기, 8장)
    [Fact]
    public void Decide_reset_in_fault_with_interlock_clears_both()
    {
        var snapshot = Snapshot(DeviceState.Fault,
            interlockLatched: true, faultCleared: true, interlockCleared: true);

        var result = DeviceStateMachine.Decide(snapshot, CommandType.Reset);

        Assert.True(result.Accepted);
        Assert.Null(result.Error);
        Assert.Contains(DeviceAction.ClearFault, result.Actions);
        Assert.Contains(DeviceAction.ReleaseInterlock, result.Actions);
        Assert.Contains(DeviceAction.EmitInterlockCleared, result.Actions);
        Assert.Equal(3, result.Actions.Count);
    }

    // 인터록만 걸린 IDLE + RESET (ICD 6장 해제 조건, 메모 2장 표)
    // FaultCleared는 FAULT가 아니므로 결과에 영향이 없어야 한다
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decide_reset_in_idle_with_interlock_recovered_releases_interlock(bool faultCleared)
    {
        var snapshot = Snapshot(DeviceState.Idle,
            interlockLatched: true, faultCleared: faultCleared, interlockCleared: true);

        var result = DeviceStateMachine.Decide(snapshot, CommandType.Reset);

        Assert.True(result.Accepted);
        Assert.Equal(DeviceState.Idle, result.NextState);
        Assert.Null(result.Error);
        Assert.Equal(
            new[] { DeviceAction.ReleaseInterlock, DeviceAction.EmitInterlockCleared },
            result.Actions.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decide_reset_in_idle_with_interlock_not_recovered_is_rejected(bool faultCleared)
    {
        var snapshot = Snapshot(DeviceState.Idle,
            interlockLatched: true, faultCleared: faultCleared, interlockCleared: false);

        var result = DeviceStateMachine.Decide(snapshot, CommandType.Reset);

        Assert.False(result.Accepted);
        Assert.Equal(DeviceState.Idle, result.NextState);
        Assert.Equal(ErrorCode.NotCleared, result.Error);
        Assert.Empty(result.Actions);
    }

    // ───────── ILK=1 중 명령 (ICD 6장, 결정 #2 우선순위 FAULT > INTERLOCK > BUSY) ─────────
    // SLEWING/TRACKING에서는 ILK=1이 생기지 않는다 (인터록 발동 시 IDLE로 내려감, 메모 2장)
    [Theory]
    [InlineData(DeviceState.Idle, CommandType.Slew, ErrorCode.Interlock)]
    [InlineData(DeviceState.Idle, CommandType.Track, ErrorCode.Interlock)]
    [InlineData(DeviceState.Idle, CommandType.OpenDome, ErrorCode.Interlock)]
    [InlineData(DeviceState.Idle, CommandType.Abort, ErrorCode.Busy)]
    [InlineData(DeviceState.Fault, CommandType.Slew, ErrorCode.Fault)]
    [InlineData(DeviceState.Fault, CommandType.Track, ErrorCode.Fault)]
    [InlineData(DeviceState.Fault, CommandType.OpenDome, ErrorCode.Fault)]
    [InlineData(DeviceState.Fault, CommandType.Abort, ErrorCode.Fault)]
    public void Decide_rejects_while_interlock_latched(
        DeviceState state, CommandType command, ErrorCode expected)
    {
        var result = DeviceStateMachine.Decide(Snapshot(state, interlockLatched: true), command);

        Assert.False(result.Accepted);
        Assert.Equal(state, result.NextState);
        Assert.Equal(expected, result.Error);
        Assert.Empty(result.Actions);
    }

    // ───────── 돔 명령 (ICD 7.1, 결정 #11) ─────────

    // CLOSE_DOME은 상태·ILK와 무관하게 항상 허용, 상태는 바뀌지 않는다
    [Theory]
    [MemberData(nameof(ReachableStateInterlockPairs))]
    public void Decide_close_dome_is_always_accepted(DeviceState state, bool interlockLatched)
    {
        var result = DeviceStateMachine.Decide(
            Snapshot(state, interlockLatched: interlockLatched), CommandType.CloseDome);

        Assert.True(result.Accepted);
        Assert.Equal(state, result.NextState);
        Assert.Null(result.Error);
        Assert.Equal(new[] { DeviceAction.CloseDome }, result.Actions.ToArray());
    }

    // OPEN_DOME은 ILK=0이고 FAULT가 아니면 허용. FAULT 중 거부는 아래 표 밖 조합에서,
    // ILK=1은 위 인터록 테스트에서 검증 (결정 #11: 장비 이상 중 돔 열기는 안전상 거부)
    [Theory]
    [InlineData(DeviceState.Idle)]
    [InlineData(DeviceState.Slewing)]
    [InlineData(DeviceState.Tracking)]
    public void Decide_open_dome_without_interlock_is_accepted(DeviceState state)
    {
        var result = DeviceStateMachine.Decide(Snapshot(state), CommandType.OpenDome);

        Assert.True(result.Accepted);
        Assert.Equal(state, result.NextState);
        Assert.Null(result.Error);
        Assert.Equal(new[] { DeviceAction.OpenDome }, result.Actions.ToArray());
    }

    // ───────── 표 밖 조합 (ILK=0) — 결정 #2: 상태 불변 + ERR ─────────
    [Theory]
    [InlineData(DeviceState.Idle, CommandType.Abort, ErrorCode.Busy)]      // ICD 7.1 ABORT 허용 상태 밖
    [InlineData(DeviceState.Idle, CommandType.Reset, ErrorCode.Busy)]      // ICD 7.1 RESET 허용 상태 밖 (FAULT도 ILK=1도 아님)
    [InlineData(DeviceState.Slewing, CommandType.Slew, ErrorCode.Busy)]    // ICD 5.2 부기
    [InlineData(DeviceState.Slewing, CommandType.Track, ErrorCode.Busy)]
    [InlineData(DeviceState.Slewing, CommandType.Reset, ErrorCode.Busy)]
    [InlineData(DeviceState.Tracking, CommandType.Slew, ErrorCode.Busy)]
    [InlineData(DeviceState.Tracking, CommandType.Track, ErrorCode.Busy)]
    [InlineData(DeviceState.Tracking, CommandType.Reset, ErrorCode.Busy)]
    [InlineData(DeviceState.Fault, CommandType.Slew, ErrorCode.Fault)]     // ICD 5.1, 결정 #2
    [InlineData(DeviceState.Fault, CommandType.Track, ErrorCode.Fault)]
    [InlineData(DeviceState.Fault, CommandType.Abort, ErrorCode.Fault)]
    [InlineData(DeviceState.Fault, CommandType.OpenDome, ErrorCode.Fault)] // 결정 #11: 안전상 거부
    public void Decide_rejects_pairs_not_in_ICD_table_with_priority_error(
        DeviceState state, CommandType command, ErrorCode expected)
    {
        var result = DeviceStateMachine.Decide(Snapshot(state), command);

        Assert.False(result.Accepted);
        Assert.Equal(expected, result.Error);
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

    // 목표 도착: TRACKING 전이 + EVT,SLEW,DONE (결정 #5, ICD 8장)
    [Fact]
    public void Apply_slew_arrived_in_slewing_emits_slew_done()
    {
        var result = DeviceStateMachine.Apply(Snapshot(DeviceState.Slewing), DeviceEvent.SlewArrived);

        Assert.Contains(DeviceAction.EmitSlewDone, result.Actions);
    }

    // 결정 #8: SLEWING이 아닐 때의 목표 도착 이벤트는 무시 (상태 유지, Actions 없음). ICD v0.2.2 후보
    [Theory]
    [InlineData(DeviceState.Idle)]
    [InlineData(DeviceState.Tracking)]
    [InlineData(DeviceState.Fault)]
    public void Apply_slew_arrived_outside_slewing_is_ignored(DeviceState state)
    {
        var result = DeviceStateMachine.Apply(Snapshot(state), DeviceEvent.SlewArrived);

        Assert.Equal(state, result.NextState);
        Assert.Empty(result.Actions);
    }

    // ILK=0에서 인터록 발동: ICD 6장 순서 (이동 중단 → 돔 닫기 → ILK 래치 → EVT)
    // 결정 #10: 돔이 이미 닫혀 있어도 CloseDome을 내보낸다 (스냅샷에 돔 상태 없음, 모델이 무시)
    [Theory]
    [InlineData(DeviceState.Slewing, true)]
    [InlineData(DeviceState.Tracking, true)]
    [InlineData(DeviceState.Idle, false)]
    [InlineData(DeviceState.Fault, false)]
    public void Apply_interlock_tripped_emits_actions_in_ICD_order(DeviceState state, bool stopsMotion)
    {
        var tail = new[]
        {
            DeviceAction.CloseDome, DeviceAction.LatchInterlock, DeviceAction.EmitInterlockActive,
        };
        var expected = stopsMotion ? tail.Prepend(DeviceAction.StopMotion).ToArray() : tail;

        var result = DeviceStateMachine.Apply(Snapshot(state), DeviceEvent.InterlockTripped);

        Assert.Equal(expected, result.Actions.ToArray());
    }

    // ILK=1에서 인터록 재발동: 상태 유지 + Actions 없음 (ICD 6장 "재발동과 EVT 중복 송신은 하지 않는다")
    [Theory]
    [InlineData(DeviceState.Idle)]
    [InlineData(DeviceState.Fault)]
    public void Apply_interlock_tripped_while_latched_does_nothing(DeviceState state)
    {
        var result = DeviceStateMachine.Apply(
            Snapshot(state, interlockLatched: true), DeviceEvent.InterlockTripped);

        Assert.Equal(state, result.NextState);
        Assert.Empty(result.Actions);
    }

    // FAULT 진입: EVT,FAULT,ACTIVE (ICD 8장). 이동 중이면 정지 (메모 4장 가정)
    [Theory]
    [InlineData(DeviceState.Idle, false)]
    [InlineData(DeviceState.Slewing, true)]
    [InlineData(DeviceState.Tracking, true)]
    public void Apply_fault_detected_enters_fault_with_event(DeviceState state, bool stopsMotion)
    {
        var result = DeviceStateMachine.Apply(Snapshot(state), DeviceEvent.FaultDetected);

        Assert.Contains(DeviceAction.EmitFaultActive, result.Actions);
        if (stopsMotion)
        {
            Assert.Contains(DeviceAction.StopMotion, result.Actions);
        }
        else
        {
            Assert.DoesNotContain(DeviceAction.StopMotion, result.Actions);
        }
    }

    // 결정 #9: FAULT 중 장비 이상 재감지는 상태 유지 + Actions 없음 (EVT 재송신 금지). ICD v0.2.2 후보
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Apply_fault_detected_while_in_fault_does_nothing(bool interlockLatched)
    {
        var result = DeviceStateMachine.Apply(
            Snapshot(DeviceState.Fault, interlockLatched: interlockLatched), DeviceEvent.FaultDetected);

        Assert.Equal(DeviceState.Fault, result.NextState);
        Assert.Empty(result.Actions);
    }

    // ───────── 불변 조건 ─────────

    // ILK=0에서 수락되는 (상태, 명령) 조합. 나머지는 거부되고 상태를 바꾸지 않아야 한다.
    // 돔 명령 (ICD 7.1, 결정 #11): CLOSE_DOME은 모든 상태에서, OPEN_DOME은 FAULT를 뺀 상태에서 허용
    private static readonly (DeviceState From, CommandType Cmd)[] CommandRowsInTable =
        new[]
        {
            (DeviceState.Idle,     CommandType.Slew),
            (DeviceState.Idle,     CommandType.Track),
            (DeviceState.Slewing,  CommandType.Abort),
            (DeviceState.Tracking, CommandType.Abort),
            (DeviceState.Fault,    CommandType.Reset),
        }
        .Concat(
            from s in Enum.GetValues<DeviceState>()
            select (s, CommandType.CloseDome))
        .Concat(
            from s in Enum.GetValues<DeviceState>()
            where s != DeviceState.Fault
            select (s, CommandType.OpenDome))
        .ToArray();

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

    // 실제로 생길 수 있는 (상태, ILK) 조합. SLEWING/TRACKING + ILK=1은 없다 (메모 2장)
    public static IEnumerable<object[]> ReachableStateInterlockPairs() => new[]
    {
        new object[] { DeviceState.Idle, false },
        new object[] { DeviceState.Idle, true },
        new object[] { DeviceState.Slewing, false },
        new object[] { DeviceState.Tracking, false },
        new object[] { DeviceState.Fault, false },
        new object[] { DeviceState.Fault, true },
    };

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

    // 표에 없는 (상태, 명령) 조합은 거부되고, 상태를 바꾸지 않고, Actions가 없다 (결정 #2)
    [Theory]
    [MemberData(nameof(CommandPairsNotInTable))]
    public void Decide_keeps_state_for_pairs_not_in_ICD_table(DeviceState state, CommandType command)
    {
        var result = DeviceStateMachine.Decide(Snapshot(state), command);

        Assert.False(result.Accepted);
        Assert.Equal(state, result.NextState);
        Assert.NotNull(result.Error);
        Assert.Empty(result.Actions);
    }

    private static DeviceSnapshot Snapshot(
        DeviceState state,
        bool interlockLatched = false,
        bool faultCleared = false,
        bool interlockCleared = false) => new(
        State: state,
        InterlockLatched: interlockLatched,
        FaultCleared: faultCleared,
        InterlockCleared: interlockCleared);
}
