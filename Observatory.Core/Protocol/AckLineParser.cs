using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Observatory.Core.Protocol;

/// <summary>
/// <c>ACK</c> 줄을 읽는다 (ICD 7.2): <c>ACK,&lt;NAME&gt;,OK|ERR,ID=n[,CODE=...]</c>.
/// 형식 규칙은 ICD 3장을 따른다: 대소문자 구분, 공백 없음, <c>KEY=VALUE</c>는 순서 무관, 모르는 키는 무시.
/// 실패하면 <paramref name="error"/>에 이유를 담는다. 호출하는 쪽이 그 줄을 무시하고 로그에 남긴다 (ICD 3장).
/// </summary>
public static class AckLineParser
{
    public static bool TryParse(string? line, [NotNullWhen(true)] out AckLine? ack, out string? error)
    {
        ack = null;
        if (string.IsNullOrEmpty(line))
        {
            error = "empty line";
            return false;
        }

        // ICD 2장: 수신 측은 \r이 붙어 있으면 제거
        var parts = line.TrimEnd('\r').Split(',');
        if (parts.Length < 3 || parts[0] != "ACK")
        {
            error = "not an ACK line";
            return false;
        }

        if (!CommandLine.TryParseWireName(parts[1], out var name))
        {
            error = $"unknown command name: {parts[1]}";
            return false;
        }

        AckResult result;
        switch (parts[2])
        {
            case "OK": result = AckResult.Ok; break;
            case "ERR": result = AckResult.Err; break;
            default:
                error = $"RESULT must be OK or ERR: {parts[2]}";
                return false;
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 3; i < parts.Length; i++)
        {
            var eq = parts[i].IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                error = $"field is not KEY=VALUE: {parts[i]}";
                return false;
            }

            var key = parts[i][..eq];
            if (!fields.TryAdd(key, parts[i][(eq + 1)..]))
            {
                error = $"duplicate key: {key}";
                return false;
            }
        }

        // ICD 7.2: ID는 1부터 증가하는 정수. 부호·소수점·공백은 받지 않는다
        if (!fields.TryGetValue("ID", out var idText)
            || !int.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || id < 1)
        {
            error = "ID missing or not a positive integer";
            return false;
        }

        AckErrorCode? code = null;
        if (result == AckResult.Err)
        {
            if (!fields.TryGetValue("CODE", out var codeText) || !TryParseCode(codeText, out var parsed))
            {
                error = "ERR without a known CODE";
                return false;
            }

            code = parsed;
        }

        ack = new AckLine(name, result, id, code);
        error = null;
        return true;
    }

    private static bool TryParseCode(string wire, out AckErrorCode code)
    {
        switch (wire)
        {
            case "BUSY": code = AckErrorCode.Busy; return true;
            case "INVALID_ARG": code = AckErrorCode.InvalidArg; return true;
            case "OUT_OF_RANGE": code = AckErrorCode.OutOfRange; return true;
            case "INTERLOCK": code = AckErrorCode.Interlock; return true;
            case "FAULT": code = AckErrorCode.Fault; return true;
            case "UNKNOWN_CMD": code = AckErrorCode.UnknownCmd; return true;
            case "NOT_CLEARED": code = AckErrorCode.NotCleared; return true;
            default: code = default; return false;
        }
    }
}
