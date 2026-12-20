namespace Observatory.Core.Commands;

/// <summary>ICD 7.1 명령 목록. 줄에 쓰는 이름(<c>OPEN_DOME</c> 등)과의 변환은 <see cref="Protocol.CommandLine"/>이 맡는다.</summary>
public enum CommandName
{
    Slew,
    Track,
    Abort,
    OpenDome,
    CloseDome,
    Reset,
}
