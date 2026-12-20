using System.Threading.Channels;

namespace Observatory.Core.Tests.Commands;

/// <summary>
/// 소켓 대신 쓰는 송신기 (결정 #13). 보낸 줄을 채널에 쌓고, 테스트는 <see cref="NextAsync"/>로 하나씩 받는다.
/// </summary>
internal sealed class FakeLineSender
{
    private readonly Channel<string> _sent = Channel.CreateUnbounded<string>();
    private readonly List<string> _all = [];

    /// <summary>줄을 보낼 때(채널에 넣기 전에) 호출된다. 송신 중에 ACK가 먼저 오는 경우를 흉내 낼 때 쓴다.</summary>
    public Action<string>? OnSend { get; set; }

    /// <summary>값이 있으면 송신 때 이 예외를 던진다.</summary>
    public Exception? FailWith { get; set; }

    public int Count
    {
        get
        {
            lock (_all)
            {
                return _all.Count;
            }
        }
    }

    public Task SendAsync(string line, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (FailWith is not null)
        {
            return Task.FromException(FailWith);
        }

        OnSend?.Invoke(line);
        lock (_all)
        {
            _all.Add(line);
        }

        _sent.Writer.TryWrite(line);
        return Task.CompletedTask;
    }

    public async Task<string> NextAsync(CancellationToken ct) => await _sent.Reader.ReadAsync(ct);
}
