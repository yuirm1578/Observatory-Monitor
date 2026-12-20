using Observatory.Core.Commands;
using System.Globalization;

namespace Observatory.Core.Protocol;

/// <summary>
/// 보낼 <c>CMD</c> 줄을 만든다 (ICD 7.2): <c>CMD,&lt;NAME&gt;,ID=n[,ALT=..,AZ=..]</c>. 종단 <c>\n</c>은 붙이지 않는다 (송신하는 쪽이 붙인다).
/// </summary>
public static class CommandLine
{
    // 결정 #22·#23: 고정 소수점, 소수 둘째 자리까지. 기본 서식("R"·"G")은 작은 값을 1E-05처럼 지수로 써서 서버가 INVALID_ARG로 거부한다.
    private const string NumberFormat = "0.##";

    public static string Build(DeviceCommand command, int id)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentOutOfRangeException.ThrowIfLessThan(id, 1);

        var head = $"CMD,{ToWireName(command.Name)},ID={id.ToString(CultureInfo.InvariantCulture)}";
        if (command.Name != CommandName.Slew)
        {
            return head;
        }

        var alt = FormatNumber(command.AltitudeDeg, "ALT");
        var az = FormatNumber(command.AzimuthDeg, "AZ");
        return $"{head},ALT={alt},AZ={az}";
    }

    /// <summary>ICD 7.1 명령 이름 (대문자, 단어 사이 밑줄).</summary>
    public static string ToWireName(CommandName name) => name switch
    {
        CommandName.Slew => "SLEW",
        CommandName.Track => "TRACK",
        CommandName.Abort => "ABORT",
        CommandName.OpenDome => "OPEN_DOME",
        CommandName.CloseDome => "CLOSE_DOME",
        CommandName.Reset => "RESET",
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "ICD 7.1에 없는 명령"),
    };

    /// <summary><see cref="ToWireName"/>의 역방향. 대소문자를 구분한다 (ICD 3장).</summary>
    public static bool TryParseWireName(string wire, out CommandName name)
    {
        switch (wire)
        {
            case "SLEW": name = CommandName.Slew; return true;
            case "TRACK": name = CommandName.Track; return true;
            case "ABORT": name = CommandName.Abort; return true;
            case "OPEN_DOME": name = CommandName.OpenDome; return true;
            case "CLOSE_DOME": name = CommandName.CloseDome; return true;
            case "RESET": name = CommandName.Reset; return true;
            default: name = default; return false;
        }
    }

    private static string FormatNumber(double? value, string key)
    {
        if (value is not double v || !double.IsFinite(v))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, $"{key}는 유한한 수여야 한다 (결정 #22)");
        }

        return v.ToString(NumberFormat, CultureInfo.InvariantCulture);
    }
}
