namespace Observatory.Core.Commands;

/// <summary>
/// 클라이언트가 보낼 명령 하나 (ICD 7.1). <c>ID</c>는 들어 있지 않다. <c>ID</c>는 보낼 때 명령 클라이언트가 붙인다 (ICD 7.2).
/// 좌표 범위는 검사하지 않는다. 범위 밖이면 서버가 <c>OUT_OF_RANGE</c>로 거부한다 (결정 #23).
/// </summary>
public sealed record DeviceCommand
{
    private DeviceCommand(CommandName name, double? altitudeDeg = null, double? azimuthDeg = null)
    {
        Name = name;
        AltitudeDeg = altitudeDeg;
        AzimuthDeg = azimuthDeg;
    }

    public CommandName Name { get; }

    /// <summary><c>SLEW</c>의 <c>ALT</c>. 다른 명령은 null.</summary>
    public double? AltitudeDeg { get; }

    /// <summary><c>SLEW</c>의 <c>AZ</c>. 다른 명령은 null.</summary>
    public double? AzimuthDeg { get; }

    public static DeviceCommand Slew(double altitudeDeg, double azimuthDeg) => new(CommandName.Slew, altitudeDeg, azimuthDeg);

    public static DeviceCommand Track() => new(CommandName.Track);

    public static DeviceCommand Abort() => new(CommandName.Abort);

    public static DeviceCommand OpenDome() => new(CommandName.OpenDome);

    public static DeviceCommand CloseDome() => new(CommandName.CloseDome);

    public static DeviceCommand Reset() => new(CommandName.Reset);
}
