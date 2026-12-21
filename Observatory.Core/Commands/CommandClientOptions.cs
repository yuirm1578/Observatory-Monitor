namespace Observatory.Core.Commands;

/// <summary>명령 클라이언트의 Timeout·Retry 설정 (ICD 7.3).</summary>
public sealed record CommandClientOptions
{
    /// <summary>ICD 7.3 기본값: 응답 Timeout 2000 ms, 최대 시도 3회 (최초 1회 + 재시도 2회).</summary>
    public static CommandClientOptions Default { get; } = new();

    /// <summary>시도 하나마다 ACK를 기다리는 시간. 0보다 커야 한다.</summary>
    public TimeSpan ResponseTimeout { get; init; } = TimeSpan.FromMilliseconds(2000);

    /// <summary>같은 줄을 보내는 최대 횟수. 1 이상이어야 한다.</summary>
    public int MaxAttempts { get; init; } = 3;
}
