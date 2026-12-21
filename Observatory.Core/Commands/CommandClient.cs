using Observatory.Core.Protocol;

namespace Observatory.Core.Commands;

/// <summary>
/// 보낸 <c>CMD</c>와 받은 <c>ACK</c>를 <c>ID</c>로 짝짓는다 (ICD 7.2). 대기 중인 명령은 최대 1개다 (ICD 7.4).
/// 소켓을 모른다: 줄 송신 함수를 주입받고, 받은 줄은 <see cref="TryHandleLine"/>으로 넘겨받는다 (결정 #13).
/// 연결 하나에 하나씩 만든다. <c>ID</c>는 1부터 증가한다 (결정 #15).
/// 응답이 없으면 같은 줄을 최대 <see cref="CommandClientOptions.MaxAttempts"/>회 보낸다 (ICD 7.3).
/// </summary>
public sealed class CommandClient
{
    private readonly Func<string, CancellationToken, Task> _sendLine;
    private readonly TimeProvider _time;
    private readonly CommandClientOptions _options;
    private readonly Action<string>? _sysLog;
    private readonly Lock _gate = new();
    private int _lastId;
    private PendingCommand? _pending;

    /// <param name="sendLine">줄 하나를 보낸다. 종단 <c>\n</c>은 보내는 쪽이 붙인다.</param>
    /// <param name="timeProvider">Timeout 타이머의 시계. 테스트에서는 가짜 시계를 넣는다.</param>
    /// <param name="options">null이면 <see cref="CommandClientOptions.Default"/> (ICD 7.3 기본값).</param>
    /// <param name="sysLog">SYS 줄 본문을 받는다 (결정 #20). 타임스탬프와 <c>SYS</c> 접두어는 로그 싱크가 붙인다.</param>
    public CommandClient(Func<string, CancellationToken, Task> sendLine, TimeProvider timeProvider, CommandClientOptions? options = null, Action<string>? sysLog = null)
    {
        ArgumentNullException.ThrowIfNull(sendLine);
        ArgumentNullException.ThrowIfNull(timeProvider);
        options ??= CommandClientOptions.Default;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.ResponseTimeout, TimeSpan.Zero, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxAttempts, 1, nameof(options));
        _sendLine = sendLine;
        _time = timeProvider;
        _options = options;
        _sysLog = sysLog;
    }

    public async Task<CommandResult> SendAsync(DeviceCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);

        PendingCommand pending;
        lock (_gate)
        {
            // 결정 #16: 대기 중이면 보내지 않고 ID도 쓰지 않는다
            if (_pending is not null)
            {
                return new CommandResult(CommandOutcome.InFlightRejected, 0, 0, null);
            }

            // 줄을 먼저 만든다. 만들다 실패하면(NaN 등) ID를 쓰지 않은 채 예외가 나간다
            var id = _lastId + 1;
            var line = CommandLine.Build(command, id);
            _lastId = id;

            // 결정 #17: 송신 전에 등록한다. 송신 도중에 ACK가 먼저 와도 짝을 잃지 않는다
            pending = new PendingCommand(id, command.Name, line);
            _pending = pending;
        }

        try
        {
            for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
            {
                if (await TryAttemptAsync(pending, ct) is { } ack)
                {
                    return ack.Result == AckResult.Ok
                        ? new CommandResult(CommandOutcome.Ok, pending.Id, attempt, null)
                        : new CommandResult(CommandOutcome.DeviceError, pending.Id, attempt, ack.Code);
                }

                _sysLog?.Invoke($"TIMEOUT id={pending.Id} attempt={attempt}");
            }

            _sysLog?.Invoke($"FAILED id={pending.Id} reason=TIMEOUT attempts={_options.MaxAttempts}");
            return new CommandResult(CommandOutcome.TimedOut, pending.Id, _options.MaxAttempts, null);
        }
        finally
        {
            // 결정 #21: 결과·취소·송신 예외 어느 경우든 대기 상태를 비운다
            lock (_gate)
            {
                if (ReferenceEquals(_pending, pending))
                {
                    _pending = null;
                }
            }
        }
    }

    /// <summary>시도 한 번: 줄을 보내고 ACK를 기다린다. 응답 Timeout이 지나면 null.</summary>
    private async Task<AckLine?> TryAttemptAsync(PendingCommand pending, CancellationToken ct)
    {
        // 결정 #17: 타이머를 송신 전에 건다. 테스트가 보낸 줄을 받은 뒤 Advance하면 타이머는 이미 걸려 있다
        using var timerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timer = Task.Delay(_options.ResponseTimeout, _time, timerCts.Token);
        try
        {
            // 재시도 때도 처음 만든 줄을 문자열 그대로 보낸다 (결정 #15)
            await _sendLine(pending.Line, ct);
            await Task.WhenAny(pending.Ack.Task, timer);

            // ACK와 타이머가 함께 끝났으면 ACK를 고른다 (결정 #18)
            if (pending.Ack.Task.IsCompleted)
            {
                return await pending.Ack.Task;
            }

            // 취소로 타이머가 끝난 경우: 결정 #21
            ct.ThrowIfCancellationRequested();
            return null;
        }
        finally
        {
            // ACK가 이겼거나 송신이 실패했으면 이 시도의 타이머를 멈춘다
            await timerCts.CancelAsync();
        }
    }

    /// <summary>
    /// 받은 줄을 넘긴다. <c>ACK</c> 줄이면 매칭 여부와 상관없이 true를 돌려준다 (결정 #13).
    /// 짝이 없는 <c>ACK</c>와 형식이 틀린 <c>ACK</c>는 SYS 줄을 남기고 무시한다 (결정 #14·#19·#20).
    /// </summary>
    public bool TryHandleLine(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var trimmed = line.TrimEnd('\r');
        if (trimmed != "ACK" && !trimmed.StartsWith("ACK,", StringComparison.Ordinal))
        {
            return false;
        }

        if (!AckLineParser.TryParse(trimmed, out var ack, out var error))
        {
            _sysLog?.Invoke($"ACK_INVALID reason={error}");
            return true;
        }

        string? ignoredReason;
        lock (_gate)
        {
            ignoredReason = _pending switch
            {
                null => "NO_PENDING",
                { Id: var id } when id != ack.Id => "ID_MISMATCH",
                { Name: var name } when name != ack.Name => "NAME_MISMATCH",
                // 결정 #18: 결과는 한 번만 정해진다. 이미 정해졌으면 두 번째 ACK는 무시한다
                var p when !p.Ack.TrySetResult(ack) => "DUPLICATE",
                _ => null,
            };
        }

        // 콜백은 lock 밖에서 부른다
        if (ignoredReason is not null)
        {
            _sysLog?.Invoke($"ACK_IGNORED id={ack.Id} name={CommandLine.ToWireName(ack.Name)} reason={ignoredReason}");
        }

        return true;
    }

    private sealed class PendingCommand(int id, CommandName name, string line)
    {
        public int Id { get; } = id;

        public CommandName Name { get; } = name;

        /// <summary>보낸 줄. 재시도 때 문자열 그대로 다시 보낸다 (결정 #15).</summary>
        public string Line { get; } = line;

        // RunContinuationsAsynchronously: TrySetResult를 부른 수신 스레드에서 SendAsync의 뒷부분이 돌지 않게 한다
        public TaskCompletionSource<AckLine> Ack { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
