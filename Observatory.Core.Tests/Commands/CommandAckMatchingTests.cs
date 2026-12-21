using Microsoft.Extensions.Time.Testing;
using Observatory.Core.Commands;
using Observatory.Core.Protocol;

namespace Observatory.Core.Tests.Commands;

/// <summary>
/// 클라이언트의 CMD 전송 → ACK 매칭 → Timeout·Retry 테스트 (M2 블록 2).
/// 기준: PROTOCOL.md v0.2.4 7.2(ID와 ACK 형식), 7.3(Timeout 2000 ms, 최대 3회 시도, 재시도 시 같은 ID), 7.4(in-flight 최대 1개),
/// docs/m2-icd-notes.md 결정 #13~#21.
/// 시계는 가짜(FakeTimeProvider)다. 시간을 앞당기지 않는 테스트에서는 Timeout이 나지 않는다.
/// 가짜 시계 규칙: 보낸 줄을 NextAsync로 받은 뒤에 Advance한다 (결정 #17: 타이머는 송신 전에 걸린다).
/// "보냈다"는 확인은 Count가 아니라 await NextAsync로 한다. "보내지 않았다"는 확인은 Advance 직후 Count로 바로 해도 된다.
/// </summary>
public class CommandAckMatchingTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(2000);

    // 생성은 이 도우미 하나로 모은다
    private static (CommandClient Client, FakeLineSender Sender, List<string> Sys, FakeTimeProvider Time) Create()
    {
        var sender = new FakeLineSender();
        var sys = new List<string>();
        var time = new FakeTimeProvider();
        var client = new CommandClient(sender.SendAsync, time, CommandClientOptions.Default, sys.Add);
        return (client, sender, sys, time);
    }

    // AGENTS 3장: 테스트마다 5초 안전장치
    private static CancellationTokenSource Guard() => new(TimeSpan.FromSeconds(5));

    // ICD 7.4: 응답 대기 중에는 새 명령을 보내지 않는다 (in-flight 최대 1개). 결정 #16: 큐 없이 즉시 거부, ID를 쓰지 않음
    [Fact]
    public async Task InFlight_명령이_1개일_때_새_명령은_거부된다()
    {
        using var cts = Guard();
        var (client, sender, _, _) = Create();

        var first = client.SendAsync(DeviceCommand.Track(), cts.Token);
        Assert.Equal("CMD,TRACK,ID=1", await sender.NextAsync(cts.Token));

        var rejected = await client.SendAsync(DeviceCommand.Abort(), cts.Token).WaitAsync(cts.Token);

        Assert.Equal(CommandOutcome.InFlightRejected, rejected.Outcome);
        Assert.Equal(1, sender.Count);

        Assert.True(client.TryHandleLine("ACK,TRACK,OK,ID=1"));
        Assert.Equal(CommandOutcome.Ok, (await first.WaitAsync(cts.Token)).Outcome);

        // 거부된 명령은 ID를 쓰지 않았으므로 다음 명령이 ID 2를 받는다
        var next = client.SendAsync(DeviceCommand.Abort(), cts.Token);
        Assert.Equal("CMD,ABORT,ID=2", await sender.NextAsync(cts.Token));
        Assert.True(client.TryHandleLine("ACK,ABORT,OK,ID=2"));
        Assert.Equal(new CommandResult(CommandOutcome.Ok, 2, 1, null), await next.WaitAsync(cts.Token));
    }

    // ICD 7.2: ACK는 CMD의 ID를 되돌려준다. 예) CMD,SLEW,ID=17,... → ACK,SLEW,OK,ID=17
    [Fact]
    public async Task ACK가_보낸_명령과_ID로_매칭된다()
    {
        using var cts = Guard();
        var (client, sender, sys, _) = Create();

        var task = client.SendAsync(DeviceCommand.Slew(60, 200), cts.Token);
        Assert.Equal("CMD,SLEW,ID=1,ALT=60,AZ=200", await sender.NextAsync(cts.Token));
        Assert.False(task.IsCompleted);

        Assert.True(client.TryHandleLine("ACK,SLEW,OK,ID=1"));

        Assert.Equal(new CommandResult(CommandOutcome.Ok, 1, 1, null), await task.WaitAsync(cts.Token));
        Assert.Empty(sys);
    }

    // ICD 7.2 "ID를 둔 이유": 모르는 ID의 ACK는 현재 명령에 붙이지 않는다. 결정 #14: NAME도 같아야 한다. 결정 #20: SYS 줄
    [Theory]
    [InlineData("ACK,SLEW,OK,ID=2", "ACK_IGNORED id=2 name=SLEW reason=ID_MISMATCH")]
    [InlineData("ACK,TRACK,OK,ID=1", "ACK_IGNORED id=1 name=TRACK reason=NAME_MISMATCH")]
    public async Task 매칭되지_않는_ACK는_무시하고_로그에_남긴다(string stray, string expectedSys)
    {
        using var cts = Guard();
        var (client, sender, sys, _) = Create();

        var task = client.SendAsync(DeviceCommand.Slew(60, 200), cts.Token);
        await sender.NextAsync(cts.Token);

        Assert.True(client.TryHandleLine(stray));

        Assert.False(task.IsCompleted);
        Assert.Equal([expectedSys], sys);

        // 대기 중인 명령은 그대로 남아 있어 맞는 ACK로 끝난다
        Assert.True(client.TryHandleLine("ACK,SLEW,OK,ID=1"));
        Assert.Equal(CommandOutcome.Ok, (await task.WaitAsync(cts.Token)).Outcome);
    }

    [Fact]
    public void 대기_중인_명령이_없을_때_온_ACK는_무시하고_로그에_남긴다()
    {
        var (client, _, sys, _) = Create();

        Assert.True(client.TryHandleLine("ACK,SLEW,OK,ID=1"));

        Assert.Equal(["ACK_IGNORED id=1 name=SLEW reason=NO_PENDING"], sys);
    }

    // 결정 #18: ERR ACK도 응답이므로 재전송하지 않고 DeviceError(CODE)로 끝낸다
    [Fact]
    public async Task ERR_ACK면_DeviceError로_끝나고_다시_보내지_않는다()
    {
        using var cts = Guard();
        var (client, sender, _, _) = Create();

        var task = client.SendAsync(DeviceCommand.Slew(60, 200), cts.Token);
        await sender.NextAsync(cts.Token);
        Assert.True(client.TryHandleLine("ACK,SLEW,ERR,ID=1,CODE=BUSY"));

        Assert.Equal(new CommandResult(CommandOutcome.DeviceError, 1, 1, AckErrorCode.Busy), await task.WaitAsync(cts.Token));
        Assert.Equal(1, sender.Count);
    }

    // 결정 #17: 대기 상태를 송신 전에 등록하므로, 송신이 끝나기 전에 ACK가 와도 짝을 잃지 않는다
    [Fact]
    public async Task 송신이_끝나기_전에_ACK가_와도_매칭된다()
    {
        using var cts = Guard();
        var (client, sender, sys, _) = Create();
        sender.OnSend = line => Assert.True(client.TryHandleLine("ACK,TRACK,OK,ID=1"));

        var result = await client.SendAsync(DeviceCommand.Track(), cts.Token).WaitAsync(cts.Token);

        Assert.Equal(new CommandResult(CommandOutcome.Ok, 1, 1, null), result);
        Assert.Empty(sys);
    }

    // 결정 #18: 같은 ACK가 두 번 와도 결과는 한 번만 정해진다
    [Fact]
    public async Task 같은_ACK가_두_번_와도_결과는_한_번이다()
    {
        using var cts = Guard();
        var (client, sender, sys, _) = Create();

        var task = client.SendAsync(DeviceCommand.Track(), cts.Token);
        await sender.NextAsync(cts.Token);
        Assert.True(client.TryHandleLine("ACK,TRACK,OK,ID=1"));
        Assert.True(client.TryHandleLine("ACK,TRACK,ERR,ID=1,CODE=BUSY"));

        Assert.Equal(new CommandResult(CommandOutcome.Ok, 1, 1, null), await task.WaitAsync(cts.Token));
        var ignored = Assert.Single(sys);
        Assert.StartsWith("ACK_IGNORED id=1 name=TRACK reason=", ignored, StringComparison.Ordinal);
    }

    // 결정 #13: ACK 줄이면 매칭 여부와 상관없이 true. 형식이 틀린 ACK 줄은 ACK_INVALID (결정 #20)
    [Fact]
    public void ACK가_아닌_줄은_false_형식이_틀린_ACK는_true와_ACK_INVALID()
    {
        var (client, _, sys, _) = Create();

        Assert.False(client.TryHandleLine("DATA,TEMP=-19.8,HUM=62,WIND=3.2,ALT=45.0,AZ=180.0,STATE=TRACKING,DOME=OPEN,ILK=0"));
        Assert.False(client.TryHandleLine("EVT,SLEW,DONE,ALT=60.0,AZ=200.0"));
        Assert.False(client.TryHandleLine("ACKNOWLEDGE,SLEW,OK,ID=1"));
        Assert.Empty(sys);

        Assert.True(client.TryHandleLine("ACK,SLEW,OK"));
        var invalid = Assert.Single(sys);
        Assert.StartsWith("ACK_INVALID reason=", invalid, StringComparison.Ordinal);
    }

    // 결정 #21: 취소하면 대기 상태를 비우고 OperationCanceledException을 그대로 올린다
    [Fact]
    public async Task 취소하면_예외를_올리고_대기_상태를_비운다()
    {
        using var cts = Guard();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        var (client, sender, _, _) = Create();

        var task = client.SendAsync(DeviceCommand.Track(), cancel.Token);
        await sender.NextAsync(cts.Token);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(cts.Token));

        var next = client.SendAsync(DeviceCommand.Abort(), cts.Token);
        Assert.Equal("CMD,ABORT,ID=2", await sender.NextAsync(cts.Token));
        Assert.True(client.TryHandleLine("ACK,ABORT,OK,ID=2"));
        Assert.Equal(CommandOutcome.Ok, (await next.WaitAsync(cts.Token)).Outcome);
    }

    // 결정 #21: 송신 예외도 대기 상태를 비우고 그대로 올린다
    [Fact]
    public async Task 송신_예외면_예외를_올리고_대기_상태를_비운다()
    {
        using var cts = Guard();
        var (client, sender, _, _) = Create();
        sender.FailWith = new IOException("broken pipe");

        await Assert.ThrowsAsync<IOException>(() => client.SendAsync(DeviceCommand.Track(), cts.Token).WaitAsync(cts.Token));

        sender.FailWith = null;
        var next = client.SendAsync(DeviceCommand.Track(), cts.Token);
        Assert.Equal("CMD,TRACK,ID=2", await sender.NextAsync(cts.Token));
        Assert.True(client.TryHandleLine("ACK,TRACK,OK,ID=2"));
        Assert.Equal(CommandOutcome.Ok, (await next.WaitAsync(cts.Token)).Outcome);
    }

    // ICD 7.3: 기본값 Timeout 2000 ms, 최대 시도 3회
    [Fact]
    public void 기본_옵션은_ICD_7_3과_같다()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(2000), CommandClientOptions.Default.ResponseTimeout);
        Assert.Equal(3, CommandClientOptions.Default.MaxAttempts);
    }

    // ICD 7.3: 응답 Timeout 기본값 2000 ms. ICD 10.1: SYS TIMEOUT id=n attempt=k
    [Fact]
    public async Task 응답이_없으면_Timeout이_발생한다()
    {
        using var cts = Guard();
        var (client, sender, sys, time) = Create();

        var task = client.SendAsync(DeviceCommand.Slew(60, 200), cts.Token);
        var first = await sender.NextAsync(cts.Token);

        time.Advance(Timeout - TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, sender.Count);
        Assert.Empty(sys);
        Assert.False(task.IsCompleted);

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(first, await sender.NextAsync(cts.Token));
        Assert.Equal(["TIMEOUT id=1 attempt=1"], sys);
    }

    // ICD 7.3: 최대 시도 3회(최초 1회 + 재시도 2회), 재시도 때 같은 ID를 다시 쓴다. 결정 #15: 줄을 문자열 그대로 다시 보낸다
    [Fact]
    public async Task Timeout_후_최대_시도_횟수만큼_같은_ID로_재전송한다()
    {
        using var cts = Guard();
        var (client, sender, sys, time) = Create();

        var task = client.SendAsync(DeviceCommand.Slew(60, 200), cts.Token);
        var lines = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            lines.Add(await sender.NextAsync(cts.Token));
            time.Advance(Timeout);
        }

        Assert.Equal(new CommandResult(CommandOutcome.TimedOut, 1, 3, null), await task.WaitAsync(cts.Token));
        Assert.All(lines, line => Assert.Equal("CMD,SLEW,ID=1,ALT=60,AZ=200", line));
        Assert.Equal(3, sender.Count);
        Assert.Equal(
            ["TIMEOUT id=1 attempt=1", "TIMEOUT id=1 attempt=2", "TIMEOUT id=1 attempt=3", "FAILED id=1 reason=TIMEOUT attempts=3"],
            sys);

        // 실패 뒤에는 대기 상태가 비워져 다음 명령을 보낼 수 있다
        var next = client.SendAsync(DeviceCommand.Track(), cts.Token);
        Assert.Equal("CMD,TRACK,ID=2", await sender.NextAsync(cts.Token));
        Assert.True(client.TryHandleLine("ACK,TRACK,OK,ID=2"));
        Assert.Equal(CommandOutcome.Ok, (await next.WaitAsync(cts.Token)).Outcome);
    }

    // 결정 #18: 같은 ID의 ACK는 몇 번째 시도 중에 와도 성공
    [Fact]
    public async Task 두_번째_시도_중에_ACK가_오면_Ok이고_시도_횟수는_2다()
    {
        using var cts = Guard();
        var (client, sender, _, time) = Create();

        var task = client.SendAsync(DeviceCommand.Track(), cts.Token);
        await sender.NextAsync(cts.Token);
        time.Advance(Timeout);
        await sender.NextAsync(cts.Token);

        Assert.True(client.TryHandleLine("ACK,TRACK,OK,ID=1"));

        Assert.Equal(new CommandResult(CommandOutcome.Ok, 1, 2, null), await task.WaitAsync(cts.Token));
    }

    // 결정 #17: ACK가 이기면 그 시도의 타이머는 취소한다. 시간이 더 흘러도 재전송·TIMEOUT 줄이 없다
    [Fact]
    public async Task ACK를_받은_뒤에는_시간이_흘러도_다시_보내지_않는다()
    {
        using var cts = Guard();
        var (client, sender, sys, time) = Create();

        var task = client.SendAsync(DeviceCommand.Track(), cts.Token);
        await sender.NextAsync(cts.Token);
        Assert.True(client.TryHandleLine("ACK,TRACK,OK,ID=1"));
        await task.WaitAsync(cts.Token);

        time.Advance(Timeout * 5);

        Assert.Equal(1, sender.Count);
        Assert.Empty(sys);
    }

    // 결정 #19: 3회 실패 뒤 늦게 온 ACK는 결과를 바꾸지 않고 SYS 줄만 남긴다
    [Fact]
    public async Task 실패_뒤_늦게_온_ACK는_무시하고_로그에_남긴다()
    {
        using var cts = Guard();
        var (client, sender, sys, time) = Create();

        var task = client.SendAsync(DeviceCommand.Track(), cts.Token);
        for (var i = 0; i < 3; i++)
        {
            await sender.NextAsync(cts.Token);
            time.Advance(Timeout);
        }

        var result = await task.WaitAsync(cts.Token);
        Assert.True(client.TryHandleLine("ACK,TRACK,OK,ID=1"));

        Assert.Equal(CommandOutcome.TimedOut, result.Outcome);
        Assert.Equal("ACK_IGNORED id=1 name=TRACK reason=NO_PENDING", sys[^1]);
    }

    // 결정 #16: 재시도 중에도 대기 중인 명령이므로 새 명령은 거부한다
    [Fact]
    public async Task 재시도_중에도_새_명령은_거부된다()
    {
        using var cts = Guard();
        var (client, sender, _, time) = Create();

        var task = client.SendAsync(DeviceCommand.Track(), cts.Token);
        await sender.NextAsync(cts.Token);
        time.Advance(Timeout);
        await sender.NextAsync(cts.Token);

        var rejected = await client.SendAsync(DeviceCommand.Abort(), cts.Token).WaitAsync(cts.Token);

        Assert.Equal(CommandOutcome.InFlightRejected, rejected.Outcome);
        Assert.Equal(2, sender.Count);
        Assert.False(task.IsCompleted);
    }

    // 결정 #21: 재시도를 기다리는 중에 취소해도 바로 끝나고 대기 상태가 비워진다
    [Fact]
    public async Task 재시도_대기_중에_취소하면_예외를_올리고_대기_상태를_비운다()
    {
        using var cts = Guard();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        var (client, sender, _, time) = Create();

        var task = client.SendAsync(DeviceCommand.Track(), cancel.Token);
        await sender.NextAsync(cts.Token);
        time.Advance(Timeout);
        await sender.NextAsync(cts.Token);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(cts.Token));

        var next = client.SendAsync(DeviceCommand.Abort(), cts.Token);
        Assert.Equal("CMD,ABORT,ID=2", await sender.NextAsync(cts.Token));
        Assert.True(client.TryHandleLine("ACK,ABORT,OK,ID=2"));
        Assert.Equal(CommandOutcome.Ok, (await next.WaitAsync(cts.Token)).Outcome);
    }
}
