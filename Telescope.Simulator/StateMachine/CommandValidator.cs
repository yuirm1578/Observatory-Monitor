// CommandValidator.cs  (결정 #3 검증 순서 ③~⑥)
// ① 줄 파싱 실패·ID 없음, ② ID 캐시 적중은 줄/세션 단계에서 처리하고 여기에 오지 않는다.
// 순수 함수: 요청 하나와 스냅샷 하나로 결과를 정한다.
using System.Globalization;

namespace Telescope.Simulator.StateMachine;

public static class CommandValidator
{
    // ICD 7.1 명령 목록. 3장: 대소문자 구분
    private static readonly Dictionary<string, CommandType> CommandNames = new(StringComparer.Ordinal)
    {
        ["SLEW"] = CommandType.Slew,
        ["TRACK"] = CommandType.Track,
        ["ABORT"] = CommandType.Abort,
        ["OPEN_DOME"] = CommandType.OpenDome,
        ["CLOSE_DOME"] = CommandType.CloseDome,
        ["RESET"] = CommandType.Reset,
    };

    // ICD 3장: '.' 소수점의 10진수. 부호만 허용하고 공백·천 단위 구분·지수 표기는 받지 않는다 (결정 #12)
    private const NumberStyles DecimalNumber = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    public static CommandDecision Evaluate(DeviceSnapshot snapshot, CommandRequest request)
    {
        // ③ UNKNOWN_CMD
        if (!CommandNames.TryGetValue(request.Name, out var command))
        {
            return Reject(snapshot, ErrorCode.UnknownCmd);
        }

        // ④ INVALID_ARG, ⑤ OUT_OF_RANGE — 인자가 있는 명령은 SLEW뿐 (ICD 7.1). 모르는 키는 무시한다 (3장)
        if (command == CommandType.Slew)
        {
            if (!TryGetNumber(request.Args, "ALT", out var alt) ||
                !TryGetNumber(request.Args, "AZ", out var az))
            {
                return Reject(snapshot, ErrorCode.InvalidArg);
            }

            // ICD 7.1: ALT 0 ~ 90, 0 ≤ AZ < 360
            if (alt is < 0 or > 90 || az is < 0 or >= 360)
            {
                return Reject(snapshot, ErrorCode.OutOfRange);
            }
        }

        // ⑥ 상태 검사
        return DeviceStateMachine.Decide(snapshot, command);
    }

    private static bool TryGetNumber(IReadOnlyDictionary<string, string> args, string key, out double value)
    {
        value = 0;
        return args.TryGetValue(key, out var text)
            && double.TryParse(text, DecimalNumber, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
    }

    private static CommandDecision Reject(DeviceSnapshot snapshot, ErrorCode code) =>
        new(false, snapshot.State, [], code);
}
