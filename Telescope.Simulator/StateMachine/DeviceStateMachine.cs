// DeviceStateMachine.cs  (ICD 5.2 상태 전이, 6장 인터록, 7.1 허용 상태)
// 순수 함수: 소켓·시간·lock을 참조하지 않고, 부수효과는 DeviceAction 값으로만 돌려준다.
// 실제 적용(목표 좌표 저장, 돔 구동, EVT 송신)은 DeviceModel의 책임이다.
// 근거 표기: "결정 #n" = docs/m2-icd-notes.md 3장 번호
namespace Telescope.Simulator.StateMachine;

public static class DeviceStateMachine
{
    // ───────── 명령 테이블 ─────────
    // ICD 5.2 명령 행 + 7.1 허용 상태. 표 한 줄 = 코드 한 줄.
    // RESET은 회복 조건에 따라 결과가 달라서 표 대신 DecideReset에서 처리한다.
    private sealed record CommandRule(
        DeviceState From, CommandType Command, DeviceState To, DeviceAction[] Actions);

    private static readonly Dictionary<(DeviceState, CommandType), CommandRule> CommandTable =
        new CommandRule[]
        {
            //  현재                  명령                    다음                  Actions
            new(DeviceState.Idle,     CommandType.Slew,      DeviceState.Slewing,  [DeviceAction.StartSlew]),
            new(DeviceState.Idle,     CommandType.Track,     DeviceState.Tracking, [DeviceAction.StartTracking]),
            new(DeviceState.Slewing,  CommandType.Abort,     DeviceState.Idle,     [DeviceAction.StopMotion]),
            new(DeviceState.Tracking, CommandType.Abort,     DeviceState.Idle,     [DeviceAction.StopMotion]),

            // 돔 명령 (ICD 7.1, 결정 #11). 상태를 바꾸지 않는다. FAULT 중 OPEN_DOME은 행이 없어 거부된다.
            new(DeviceState.Idle,     CommandType.OpenDome,  DeviceState.Idle,     [DeviceAction.OpenDome]),
            new(DeviceState.Slewing,  CommandType.OpenDome,  DeviceState.Slewing,  [DeviceAction.OpenDome]),
            new(DeviceState.Tracking, CommandType.OpenDome,  DeviceState.Tracking, [DeviceAction.OpenDome]),
            new(DeviceState.Idle,     CommandType.CloseDome, DeviceState.Idle,     [DeviceAction.CloseDome]),
            new(DeviceState.Slewing,  CommandType.CloseDome, DeviceState.Slewing,  [DeviceAction.CloseDome]),
            new(DeviceState.Tracking, CommandType.CloseDome, DeviceState.Tracking, [DeviceAction.CloseDome]),
            new(DeviceState.Fault,    CommandType.CloseDome, DeviceState.Fault,    [DeviceAction.CloseDome]),
        }
        .ToDictionary(r => (r.From, r.Command)); // 같은 (상태, 명령) 행이 두 번 있으면 타입 초기화 시점에 실패한다

    // ICD 6장: ILK=1 동안 거부되는 명령
    private static readonly HashSet<CommandType> BlockedByInterlock =
        [CommandType.Slew, CommandType.Track, CommandType.OpenDome];

    public static CommandDecision Decide(DeviceSnapshot snapshot, CommandType command)
    {
        if (command == CommandType.Reset)
        {
            return DecideReset(snapshot);
        }

        var blocked = snapshot.InterlockLatched && BlockedByInterlock.Contains(command);

        if (!blocked && CommandTable.TryGetValue((snapshot.State, command), out var rule))
        {
            return new CommandDecision(true, rule.To, rule.Actions, null);
        }

        return Reject(snapshot, RejectionCode(snapshot, command));
    }

    // ICD 5.2 부기·6장 해제 조건: FAULT와 ILK를 함께 해제하려 시도하고,
    // 활성인 조건이 하나라도 미회복이면 NOT_CLEARED로 거부하며 어느 것도 해제하지 않는다.
    private static CommandDecision DecideReset(DeviceSnapshot snapshot)
    {
        var faultActive = snapshot.State == DeviceState.Fault;
        var interlockActive = snapshot.InterlockLatched;

        if (!faultActive && !interlockActive)
        {
            return Reject(snapshot, RejectionCode(snapshot, CommandType.Reset)); // ICD 7.1 허용 상태 밖
        }

        var recovered =
            (!faultActive || snapshot.FaultCleared) &&
            (!interlockActive || snapshot.InterlockCleared);

        if (!recovered)
        {
            return Reject(snapshot, ErrorCode.NotCleared);
        }

        var actions = new List<DeviceAction>();
        if (faultActive)
        {
            actions.Add(DeviceAction.ClearFault);
        }

        if (interlockActive)
        {
            actions.Add(DeviceAction.ReleaseInterlock);
            actions.Add(DeviceAction.EmitInterlockCleared);
        }

        var next = faultActive ? DeviceState.Idle : snapshot.State;
        return new CommandDecision(true, next, actions, null);
    }

    // 결정 #2: 허용 상태 밖이면 상태 불변 + ERR. 우선순위 FAULT > INTERLOCK > BUSY
    private static ErrorCode RejectionCode(DeviceSnapshot snapshot, CommandType command)
    {
        if (snapshot.State == DeviceState.Fault)
        {
            return ErrorCode.Fault;
        }

        if (snapshot.InterlockLatched && BlockedByInterlock.Contains(command))
        {
            return ErrorCode.Interlock;
        }

        return ErrorCode.Busy;
    }

    private static CommandDecision Reject(DeviceSnapshot snapshot, ErrorCode code) =>
        new(false, snapshot.State, [], code);

    // ───────── 이벤트 테이블 ─────────
    // ICD 5.2 이벤트 행 + 6장 발동 순서 + 8장 EVT. 표 한 줄 = 코드 한 줄.
    // 표에 없는 조합은 무시한다 (상태 유지, Actions 없음):
    //   SLEWING 밖의 목표 도착 (결정 #8), FAULT 중 장비 이상 재감지 (결정 #9)
    private sealed record EventRule(
        DeviceState From, DeviceEvent Event, DeviceState To, DeviceAction[] Actions);

    private static readonly Dictionary<(DeviceState, DeviceEvent), EventRule> EventTable =
        new EventRule[]
        {
            //  현재                  이벤트                        다음                  Actions
            new(DeviceState.Slewing,  DeviceEvent.SlewArrived,      DeviceState.Tracking, [DeviceAction.EmitSlewDone]),

            // 인터록 발동 (6장 순서: 이동 중단 → 돔 닫기 → ILK 래치 → EVT). CloseDome은 항상 낸다 (결정 #10)
            new(DeviceState.Idle,     DeviceEvent.InterlockTripped, DeviceState.Idle,
                [DeviceAction.CloseDome, DeviceAction.LatchInterlock, DeviceAction.EmitInterlockActive]),
            new(DeviceState.Slewing,  DeviceEvent.InterlockTripped, DeviceState.Idle,
                [DeviceAction.StopMotion, DeviceAction.CloseDome, DeviceAction.LatchInterlock, DeviceAction.EmitInterlockActive]),
            new(DeviceState.Tracking, DeviceEvent.InterlockTripped, DeviceState.Idle,
                [DeviceAction.StopMotion, DeviceAction.CloseDome, DeviceAction.LatchInterlock, DeviceAction.EmitInterlockActive]),
            new(DeviceState.Fault,    DeviceEvent.InterlockTripped, DeviceState.Fault,
                [DeviceAction.CloseDome, DeviceAction.LatchInterlock, DeviceAction.EmitInterlockActive]),

            // 장비 이상 → FAULT 진입 + EVT,FAULT,ACTIVE (8장). 이동 중이면 정지 (메모 4장 가정)
            new(DeviceState.Idle,     DeviceEvent.FaultDetected,    DeviceState.Fault,    [DeviceAction.EmitFaultActive]),
            new(DeviceState.Slewing,  DeviceEvent.FaultDetected,    DeviceState.Fault,    [DeviceAction.StopMotion, DeviceAction.EmitFaultActive]),
            new(DeviceState.Tracking, DeviceEvent.FaultDetected,    DeviceState.Fault,    [DeviceAction.StopMotion, DeviceAction.EmitFaultActive]),
        }
        .ToDictionary(r => (r.From, r.Event));

    public static EventOutcome Apply(DeviceSnapshot snapshot, DeviceEvent evt)
    {
        // ICD 6장: 이미 ILK=1이면 재발동과 EVT 중복 송신은 하지 않는다
        var alreadyLatched = evt == DeviceEvent.InterlockTripped && snapshot.InterlockLatched;

        if (!alreadyLatched && EventTable.TryGetValue((snapshot.State, evt), out var rule))
        {
            return new EventOutcome(rule.To, rule.Actions);
        }

        return new EventOutcome(snapshot.State, []);
    }
}
