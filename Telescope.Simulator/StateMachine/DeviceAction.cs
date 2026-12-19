// DeviceAction.cs  (ICD 5.2, 6장, 8장. 순서 있는 리스트로 돌려준다)
namespace Telescope.Simulator.StateMachine;

public enum DeviceAction
{
    StartSlew, StartTracking, StopMotion,
    OpenDome, CloseDome,
    LatchInterlock, ReleaseInterlock, ClearFault,
    EmitSlewDone, EmitInterlockActive, EmitInterlockCleared, EmitFaultActive,
}
