namespace Telescope.Simulator.StateMachine;

public static class DeviceStateMachine
{
    public static CommandDecision Decide(DeviceSnapshot snapshot, CommandType command)
    {
        CommandDecision decision = new CommandDecision(false, snapshot.State, new DeviceAction[] { }, null);
  

        if (snapshot.State == DeviceState.Idle)
        {
            if(command ==CommandType.Slew)
            {
                decision = new CommandDecision(true, DeviceState.Slewing, new[] { DeviceAction.StartSlew }, null);
            }
            else if(command == CommandType.Track)
            {
                decision = new CommandDecision(true, DeviceState.Tracking, new[] { DeviceAction.StartTracking }, null);
            }
        }

        //=> throw new NotImplementedException();

        return decision;
    }

    public static EventOutcome Apply(DeviceSnapshot snapshot, DeviceEvent evt)
        => throw new NotImplementedException();


}
