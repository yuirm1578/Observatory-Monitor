using Observatory.Core.Commands;
using Observatory.Core.Protocol;

namespace Observatory.Core.Tests.Commands;

/// <summary>
/// 클라이언트의 CMD 전송 → ACK 매칭 → Timeout·Retry 테스트 (M2 블록 2).
/// 기준: PROTOCOL.md v0.2.4 7.2(ID와 ACK 형식), 7.3(Timeout 2000 ms, 최대 3회 시도, 재시도 시 같은 ID), 7.4(in-flight 최대 1개),
/// docs/m2-icd-notes.md 결정 #13~#21.
/// Timeout·Retry 두 자리는 다음 커밋(TimeProvider 주입)에서 Skip을 푼다.
/// </summary>
public class CommandAckMatchingTests
{
    private const string Pending = "M2 블록 2 Timeout·Retry 커밋에서 구현";

    // 생성은 이 도우미 하나로 모은다. Timeout 커밋에서 TimeProvider가 생성자에 추가돼도 여기만 고친다.
    private static (CommandClient Client, FakeLineSender Sender, List<string> Sys) Create()
    {
        var sender = new FakeLineSender();
        var sys = new List<string>();
        var client = new CommandClient(sender.SendAsync, sys.Add);
        return (client, sender, sys);
    }

    // AGENTS 3장: 테스트마다 5초 안전장치
    private static CancellationTokenSource Guard() => new(TimeSpan.FromSeconds(5));

    // ICD 7.4: 응답 대기 중에는 새 명령을 보내지 않는다 (in-flight 최대 1개). 결정 #16: 큐 없이 즉시 거부, ID를 쓰지 않음
    [Fact]
    public async Task InFlight_명령이_1개일_때_새_명령은_거부된다()
    {
        using var cts = Guard();
        var (client, sender, _) = Create();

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
        var (client, sender, sys) = Create();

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
        var (client, sender, sys) = Create();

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
        var (client, _, sys) = Create();

        Assert.True(client.TryHandleLine("ACK,SLEW,OK,ID=1"));

        Assert.Equal(["ACK_IGNORED id=1 name=SLEW reason=NO_PENDING"], sys);
    }

    // 결정 #18: ERR ACK도 응답이므로 재전송하지 않고 DeviceError(CODE)로 끝낸다
    [Fact]
    public async Task ERR_ACK면_DeviceError로_끝나고_다시_보내지_않는다()
    {
        using var cts = Guard();
        var (client, sender, _) = Create();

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
        var (client, sender, sys) = Create();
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
        var (client, sender, sys) = Create();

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
        var (client, _, sys) = Create();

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
        var (client, sender, _) = Create();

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
        var (client, sender, _) = Create();
        sender.FailWith = new IOException("broken pipe");

        await Assert.ThrowsAsync<IOException>(() => client.SendAsync(DeviceCommand.Track(), cts.Token).WaitAsync(cts.Token));

        sender.FailWith = null;
        var next = client.SendAsync(DeviceCommand.Track(), cts.Token);
        Assert.Equal("CMD,TRACK,ID=2", await sender.NextAsync(cts.Token));
        Assert.True(client.TryHandleLine("ACK,TRACK,OK,ID=2"));
        Assert.Equal(CommandOutcome.Ok, (await next.WaitAsync(cts.Token)).Outcome);
    }

    // ICD 7.3: 응답 Timeout 기본값 2000 ms
    [Fact(Skip = Pending)]
    public void 응답이_없으면_Timeout이_발생한다()
    {
    }

    // ICD 7.3: 최대 시도 3회(최초 1회 + 재시도 2회), 재시도 때 같은 ID를 다시 쓴다
    [Fact(Skip = Pending)]
    public void Timeout_후_최대_시도_횟수만큼_같은_ID로_재전송한다()
    {
    }
}
