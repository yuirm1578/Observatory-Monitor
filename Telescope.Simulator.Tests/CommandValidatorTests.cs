using Telescope.Simulator.StateMachine;
using Xunit;

namespace Telescope.Simulator.Tests.StateMachine;

// 검증 순서 (결정 #3): ③ UNKNOWN_CMD → ④ INVALID_ARG → ⑤ OUT_OF_RANGE → ⑥ 상태 검사(Decide)
// ①(줄 파싱 실패·ID 없음)과 ②(ID 캐시)는 줄/세션 단계라 CommandValidator 범위 밖이다.
// 근거 표기: "ICD x.y" = PROTOCOL.md 절 번호, "결정 #n" = docs/m2-icd-notes.md 3장 번호
public sealed class CommandValidatorTests
{
    // ───────── ⑥ 상태 검사는 Decide에 위임 ─────────

    // 올바른 요청이면 Evaluate 결과는 Decide와 같다 (모든 상태 × 명령)
    [Theory]
    [MemberData(nameof(AllStatesWithValidRequests))]
    public void Evaluate_valid_request_delegates_to_Decide(
        DeviceState state, bool interlockLatched, string name, CommandType command)
    {
        var snapshot = Snapshot(state, interlockLatched);
        var request = Request(name, ValidArgsFor(command));

        var actual = CommandValidator.Evaluate(snapshot, request);
        var expected = DeviceStateMachine.Decide(snapshot, command);

        Assert.Equal(expected.Accepted, actual.Accepted);
        Assert.Equal(expected.NextState, actual.NextState);
        Assert.Equal(expected.Error, actual.Error);
        Assert.Equal(expected.Actions.ToArray(), actual.Actions.ToArray());
    }

    // ───────── ③ UNKNOWN_CMD (ICD 7.1 명령 목록, 3장 대소문자 구분) ─────────
    [Theory]
    [InlineData("FOO")]
    [InlineData("slew")]       // 대소문자 구분
    [InlineData("Slew")]
    [InlineData("OPENDOME")]
    [InlineData("")]
    public void Evaluate_unknown_name_is_UNKNOWN_CMD(string name)
    {
        AssertRejected(DeviceState.Idle, Request(name), ErrorCode.UnknownCmd);
    }

    // ───────── ④ INVALID_ARG (ICD 7.2 "인자 누락·형식 오류", 3장 숫자 형식) ─────────
    // null = 키 없음
    [Theory]
    [InlineData(null, "200")]
    [InlineData("60", null)]
    [InlineData(null, null)]
    [InlineData("abc", "200")]
    [InlineData("60", "")]
    [InlineData("60,5", "200")]     // 소수점은 '.'만
    [InlineData("60.5.1", "200")]
    [InlineData(" 60", "200")]      // 값 안팎 공백 금지
    [InlineData("1e1", "200")]      // 지수 표기는 10진수 표기가 아님 (결정 #12)
    [InlineData("NaN", "200")]
    [InlineData("Infinity", "200")]
    public void Evaluate_slew_with_bad_args_is_INVALID_ARG(string? alt, string? az)
    {
        AssertRejected(DeviceState.Idle, SlewRequest(alt, az), ErrorCode.InvalidArg);
    }

    // ───────── ⑤ OUT_OF_RANGE (ICD 7.1: ALT 0 ~ 90, 0 ≤ AZ < 360) ─────────
    [Theory]
    [InlineData("-0.1", "200")]
    [InlineData("90.1", "200")]
    [InlineData("60", "-1")]
    [InlineData("60", "360")]       // 360은 범위 밖 (결정 #4)
    [InlineData("60", "360.5")]
    public void Evaluate_slew_out_of_range_is_OUT_OF_RANGE(string alt, string az)
    {
        AssertRejected(DeviceState.Idle, SlewRequest(alt, az), ErrorCode.OutOfRange);
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("90", "359.999")]
    [InlineData("45.5", "180")]
    [InlineData("-0", "0")]         // -0은 0과 같다
    public void Evaluate_slew_on_range_boundary_is_accepted(string alt, string az)
    {
        var result = CommandValidator.Evaluate(Snapshot(DeviceState.Idle), SlewRequest(alt, az));

        Assert.True(result.Accepted);
        Assert.Equal(DeviceState.Slewing, result.NextState);
    }

    // ───────── 검증 순서: 앞 단계 오류가 뒤 단계 오류보다 먼저 나온다 ─────────
    [Theory]
    // ③ > ⑥: 상태 오류가 있어도 이름 오류가 먼저
    [InlineData(DeviceState.Fault, false, "FOO", null, null, ErrorCode.UnknownCmd)]
    [InlineData(DeviceState.Idle, true, "FOO", null, null, ErrorCode.UnknownCmd)]
    // ④ > ⑤: 형식 오류와 범위 오류가 같이 있으면 형식 오류
    [InlineData(DeviceState.Idle, false, "SLEW", "abc", "400", ErrorCode.InvalidArg)]
    // ④ > ⑥: 상태 오류(BUSY/FAULT/INTERLOCK)보다 인자 오류가 먼저
    [InlineData(DeviceState.Slewing, false, "SLEW", "60", null, ErrorCode.InvalidArg)]
    [InlineData(DeviceState.Fault, false, "SLEW", null, "200", ErrorCode.InvalidArg)]
    [InlineData(DeviceState.Idle, true, "SLEW", "abc", "200", ErrorCode.InvalidArg)]
    // ⑤ > ⑥: 상태 오류보다 범위 오류가 먼저
    [InlineData(DeviceState.Slewing, false, "SLEW", "100", "200", ErrorCode.OutOfRange)]
    [InlineData(DeviceState.Fault, false, "SLEW", "60", "360", ErrorCode.OutOfRange)]
    [InlineData(DeviceState.Idle, true, "SLEW", "-1", "200", ErrorCode.OutOfRange)]
    // 인자가 올바르면 그제야 상태 오류
    [InlineData(DeviceState.Slewing, false, "SLEW", "60", "200", ErrorCode.Busy)]
    [InlineData(DeviceState.Fault, false, "SLEW", "60", "200", ErrorCode.Fault)]
    [InlineData(DeviceState.Idle, true, "SLEW", "60", "200", ErrorCode.Interlock)]
    public void Evaluate_reports_errors_in_validation_order(
        DeviceState state, bool interlockLatched, string name, string? alt, string? az, ErrorCode expected)
    {
        var request = name == "SLEW" ? SlewRequest(alt, az) : Request(name);

        AssertRejected(state, request, expected, interlockLatched);
    }

    // ───────── 모르는 키는 무시한다 (ICD 3장 하위 호환) ─────────
    [Fact]
    public void Evaluate_ignores_unknown_keys_and_ID()
    {
        var request = Request("SLEW", new()
        {
            ["ID"] = "17",
            ["ALT"] = "60",
            ["AZ"] = "200",
            ["FOO"] = "bar",
        });

        var result = CommandValidator.Evaluate(Snapshot(DeviceState.Idle), request);

        Assert.True(result.Accepted);
        Assert.Equal(new[] { DeviceAction.StartSlew }, result.Actions.ToArray());
    }

    // 인자가 없는 명령은 인자를 검사하지 않는다 (붙어 온 키는 모르는 키로 무시)
    [Fact]
    public void Evaluate_does_not_validate_args_of_commands_without_args()
    {
        var request = Request("TRACK", new() { ["ALT"] = "abc" });

        var result = CommandValidator.Evaluate(Snapshot(DeviceState.Idle), request);

        Assert.True(result.Accepted);
        Assert.Equal(DeviceState.Tracking, result.NextState);
    }

    // ───────── 도우미 ─────────

    private static readonly (string Name, CommandType Command)[] Names =
    {
        ("SLEW", CommandType.Slew),
        ("TRACK", CommandType.Track),
        ("ABORT", CommandType.Abort),
        ("OPEN_DOME", CommandType.OpenDome),
        ("CLOSE_DOME", CommandType.CloseDome),
        ("RESET", CommandType.Reset),
    };

    // 실제로 생길 수 있는 (상태, ILK) 조합 × ICD 7.1 명령 이름
    public static IEnumerable<object[]> AllStatesWithValidRequests() =>
        from pair in new[]
        {
            (DeviceState.Idle, false), (DeviceState.Idle, true),
            (DeviceState.Slewing, false), (DeviceState.Tracking, false),
            (DeviceState.Fault, false), (DeviceState.Fault, true),
        }
        from n in Names
        select new object[] { pair.Item1, pair.Item2, n.Name, n.Command };

    private static Dictionary<string, string> ValidArgsFor(CommandType command) =>
        command == CommandType.Slew ? new() { ["ALT"] = "60", ["AZ"] = "200" } : new();

    private static void AssertRejected(
        DeviceState state, CommandRequest request, ErrorCode expected, bool interlockLatched = false)
    {
        var result = CommandValidator.Evaluate(Snapshot(state, interlockLatched), request);

        Assert.False(result.Accepted);
        Assert.Equal(state, result.NextState);
        Assert.Equal(expected, result.Error);
        Assert.Empty(result.Actions);
    }

    private static CommandRequest SlewRequest(string? alt, string? az)
    {
        var args = new Dictionary<string, string>();
        if (alt is not null)
        {
            args["ALT"] = alt;
        }

        if (az is not null)
        {
            args["AZ"] = az;
        }

        return Request("SLEW", args);
    }

    private static CommandRequest Request(string name, Dictionary<string, string>? args = null) =>
        new(name, args ?? new Dictionary<string, string>());

    private static DeviceSnapshot Snapshot(DeviceState state, bool interlockLatched = false) => new(
        State: state,
        InterlockLatched: interlockLatched,
        FaultCleared: false,
        InterlockCleared: false);
}
