using System.ComponentModel;
using System.Reflection;

namespace Observatory.Core.Connection; 

public enum ConnectionState
{
    [Description("Disconnected")]
    Disconnected = 0,  // 끊김 (초기값, 정상 종료 포함)
    [Description("Connecting")]
    Connecting,        // 접속 시도 중
    [Description("Connected")]
    Connected,         // 접속 완료, 읽기 루프 동작 중
    [Description("Faulted")]
    Faulted            // 오류 (접속 실패 등)
}

public static class EnumExtensions
{
    // Description 값을 가져오는 확장 메서드
    public static string GetDescription(this Enum value)
    {
        // 정의되지 않은 값이면 GetField가 null을 돌려주고, 다음 줄의 GetCustomAttribute가 예외를 던진다 (기존 동작 유지).
        FieldInfo field = value.GetType().GetField(value.ToString())!;
        DescriptionAttribute? attribute = field.GetCustomAttribute<DescriptionAttribute>();
        
        return attribute == null ? value.ToString() : attribute.Description;
    }
}