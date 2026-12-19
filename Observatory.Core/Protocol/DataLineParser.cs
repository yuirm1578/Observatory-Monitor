using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Observatory.Core.Protocol;
public static class DataLineParser
{
    public static bool TryParse(string? line, [NotNullWhen(true)] out TelemetrySample? sample, out string? error)
    {
        if(string.IsNullOrWhiteSpace(line))
        {
            sample = null;
            error = "Input line is no value.";
            return false;
        }

        line = line.TrimEnd('\r', '\n');

        var parts = line.Split(',');
        if (!parts[0].Trim().Equals("DATA", StringComparison.Ordinal))
        {
            sample = null;
            error = "Invalid data line format.";
            return false;
        }

        Dictionary<string, string> data = new Dictionary<string, string>();
        for (var i = 1; i < parts.Length; i++)
        {
            var part = parts[i];
            int eq = part.IndexOf('=');
           
            if (eq == -1)                          // '=' 자체가 없음
            {
                sample = null;
                error = $"Invalid data line format: {part}";
                return false;
            }

            var key = part.Substring(0, eq).Trim();       // ← 키·값을 Trim한 뒤에
            var value = part.Substring(eq + 1).Trim();

            if (key.Length == 0)                   // 키가 비었는지는 Trim 후에 판단
            {
                sample = null;
                error = $"Invalid data line format: {part}";
                return false;
            }
            
            if(!data.TryAdd(key, value))
            {
                sample = null;
                error = $"Duplicate key found: {key}";
                return false;
            }
        }
        
        if(!TryGetDouble(data, "TEMP",-60,40 ,out var temp, out error,true)) // CCD온도
        {
            sample = null;
            return false;
        }
        if(!TryGetDouble(data, "WIND",0,60 ,out var wind, out error,true))
        {
            sample = null;
            return false;
        }
        if(!TryGetDouble(data, "ALT", 0, 90 ,out var alt, out error,true))
        {
            sample = null;
            return false;
        }
        if(!TryGetDouble(data, "AZ",0,360 ,out var az, out error, false))
        {
            sample = null;
            return false;
        }
        if(!TryGetInt(data, "HUM", 0, 100, out var hum, out error))
        {
            sample = null;
            return false;
        }
        if(!TryGetEnum<DeviceState>(data,"STATE", out var state, out error ))
        {
            sample = null;
            return false;
        }
        if(!TryGetEnum<DomeState>(data,"DOME", out var dome, out error ))
        {
            sample = null;
            return false;
        }
        if(!TryGetBool(data,"ILK", out var ilk, out error ))
        {
            sample = null;
            return false;
        }

        sample = new TelemetrySample(
         TemperatureC: temp,
         HumidityPercent: hum,
         WindSpeedMps: wind,
         AltitudeDeg: alt,
         AzimuthDeg: az,
         State: state,
         Dome: dome,
         InterlockLatched: ilk);
        error = null;
        return true;
    }

    private static bool TryGetDouble(
    Dictionary<string, string> data, string key,
    double min, double max,
    out double value, out string? error,
    bool maxInclusive)
    {
        //특정 키가 존재하면 그에 해당하는 값을 반환하고 true를 리턴하며, 키가 존재하지 않으면 대안(기본값)을 처리할 수 있도록 false를 리턴합니다.
        if (!data.TryGetValue(key, out var dataValue))
        {
            value = 0;
            error = $"Missing required key : {key}";
            return false;
        }

        //NumberStyles.Float와 InvariantCulture는 소수점을 .으로만 인식하게 하는 조합
        if(!double.TryParse(dataValue,NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleValue))
        {
            value = 0;
            error = $"{key} fail convert : {dataValue}";
            return false;
        }

        if (maxInclusive)
        {
            if(!(min <= doubleValue && doubleValue <= max)) 
            {
                value = 0;
                error = $"{key} range exceeded : {doubleValue}";
                return false;
            }
        }
        else
        {
            if(!(min <= doubleValue && doubleValue < max)) 
            {
                value = 0;
                error = $"{key} range exceeded : {doubleValue}";
                return false;
            }   
        }

        value = doubleValue;
        error = null;
        return true;
    }

    private static bool TryGetInt(
    Dictionary<string, string> data, string key,
    int min, int max,
    out int value, out string? error)
    {
        if (!data.TryGetValue(key, out var dataValue))
        {
            value = 0;
            error = $"Missing required key : {key}";
            return false;
        }

        if(!int.TryParse(dataValue,NumberStyles.Integer,CultureInfo.InvariantCulture, out var intValue))
        {
            value=0;
            error = $"{key} fail convert : {dataValue}";
            return false;
        }

        if(!(min <= intValue && intValue <= max)) 
        {
            value=0;
            error = $"{key} range exceeded : {intValue}";
            return false;
        }

        value = intValue;
        error = null;   
        return true;
    }

    private static bool TryGetEnum<T>(
        Dictionary<string, string> data, string key,
        out T value, out string? error) where T : struct, Enum
    {
        if (!data.TryGetValue(key, out var dataValue))
        {
            value = default(T);
            error = $"Missing required key : {key}";
            return false;
        }

        if(!Enum.IsDefined(typeof(T), dataValue))
        {
            value = default(T);
            error = $"{key} not defined : {dataValue}";
            return false;
        }
        
        if(!Enum.TryParse<T>(dataValue, out var enumValue))
        {
            value = default(T);
            error = $"{key} fail convert : {dataValue}";
            return false;
        }

        value = enumValue;
        error = null;
        return true;
    }

    private static bool TryGetBool(
    Dictionary<string, string> data, string key,
    out bool value, out string? error)
    {
        if (!data.TryGetValue(key, out var dataValue))
        {
            value = false;
            error = $"Missing required key : {key}";
            return false;
        }

        if(dataValue.Equals("0", StringComparison.Ordinal))
        {
            value = false;
            error = null;
            return true;
        }
        else if(dataValue.Equals("1", StringComparison.Ordinal))
        {
            value = true;
            error = null;
            return true;
        }
        else
        {
            value = false;
            error = $"{key} fail convert : {dataValue}";
            return false;
        }        
    }
}