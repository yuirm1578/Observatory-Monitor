// Observatory.Core/Protocol/DeviceState.cs
namespace Observatory.Core.Protocol;

public enum DeviceState
{
    IDLE,
    SLEWING,
    TRACKING,
    FAULT
}
