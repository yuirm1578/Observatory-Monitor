// CommandRequest.cs  (줄 파싱이 끝난 뒤의 이름 + KEY=VALUE 맵)
namespace Telescope.Simulator.StateMachine;

public sealed record CommandRequest(string Name, IReadOnlyDictionary<string, string> Args);
