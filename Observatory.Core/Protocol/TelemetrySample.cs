namespace Observatory.Core.Protocol;

//위치기반 record
public record TelemetrySample(
    double TemperatureC,
    int HumidityPercent,
    double WindSpeedMps,
    double AltitudeDeg,
    double AzimuthDeg,
    DeviceState State,
    DomeState Dome,
    bool InterlockLatched
)
{ }

