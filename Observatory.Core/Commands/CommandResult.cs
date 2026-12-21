using Observatory.Core.Protocol;

namespace Observatory.Core.Commands;

public enum CommandOutcome
{
    /// <summary><c>ACK,..,OK</c>를 받았다.</summary>
    Ok,

    /// <summary><c>ACK,..,ERR</c>를 받았다. 코드는 <see cref="CommandResult.ErrorCode"/>.</summary>
    DeviceError,

    /// <summary>최대 시도 횟수만큼 보냈지만 응답이 없었다 (ICD 7.3 <c>FAILED(TIMEOUT)</c>).</summary>
    TimedOut,

    /// <summary>대기 중인 명령이 있어 보내지 않았다 (ICD 7.4, 결정 #16). <c>ID</c>도 쓰지 않았다.</summary>
    InFlightRejected,
}

/// <param name="Id">보낸 줄의 <c>ID</c>. 보내지 않았으면 0.</param>
/// <param name="Attempts">보낸 횟수. 보내지 않았으면 0.</param>
/// <param name="ErrorCode"><see cref="CommandOutcome.DeviceError"/>일 때만 값이 있다.</param>
public sealed record CommandResult(CommandOutcome Outcome, int Id, int Attempts, AckErrorCode? ErrorCode);
