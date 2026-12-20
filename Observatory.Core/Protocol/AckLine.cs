using Observatory.Core.Commands;

namespace Observatory.Core.Protocol;

public enum AckResult
{
    Ok,
    Err,
}

/// <summary>
/// 받은 <c>ACK</c> 줄 하나 (ICD 7.2): <c>ACK,&lt;NAME&gt;,OK|ERR,ID=n[,CODE=...]</c>.
/// <paramref name="Code"/>는 <see cref="AckResult.Err"/>일 때만 값이 있다.
/// </summary>
public sealed record AckLine(CommandName Name, AckResult Result, int Id, AckErrorCode? Code);
