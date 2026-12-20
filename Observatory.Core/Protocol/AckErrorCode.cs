namespace Observatory.Core.Protocol;

/// <summary>ICD 7.2 <c>CODE</c> 표 7종. 줄 표기(<c>INVALID_ARG</c> 등)와의 변환은 <see cref="AckLineParser"/>가 맡는다.</summary>
public enum AckErrorCode
{
    Busy,
    InvalidArg,
    OutOfRange,
    Interlock,
    Fault,
    UnknownCmd,
    NotCleared,
}
