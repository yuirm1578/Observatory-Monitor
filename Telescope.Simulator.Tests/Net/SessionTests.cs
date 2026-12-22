using System.Text;
using Telescope.Simulator.Net;

namespace Telescope.Simulator.Tests.Net;

public class SessionTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    // T1. ReadLineAsync는 \r을 지워 주므로 원시 바이트로 확인해야 NewLine 실수를 잡는다.
    [Fact]
    public async Task SendLineAsync_sends_line_terminated_with_LF_only()
    {
        using var cts = new CancellationTokenSource(Timeout);
        await using var conn = await LoopbackConnection.CreateAsync(cts.Token);
        await using var session = new Session(conn.ServerSide.GetStream());

        await session.SendLineAsync("HELLO", cts.Token);

        var buffer = new byte[6];
        await conn.ClientSide.GetStream().ReadExactlyAsync(buffer, cts.Token);
        Assert.Equal("HELLO\n", Encoding.ASCII.GetString(buffer));   // "\r\n"이면 "HELLO\r"이 된다
    }

    // T2. 여러 스레드가 한꺼번에 보내도 줄이 섞이거나 깨지지 않는다.
    [Fact]
    public async Task Concurrent_sends_do_not_corrupt_lines()
    {
        const int lineCount = 50;
        const int lineLength = 200;
        using var cts = new CancellationTokenSource(Timeout);
        await using var conn = await LoopbackConnection.CreateAsync(cts.Token);
        await using var session = new Session(conn.ServerSide.GetStream());

        // 수신을 먼저 시작한다. 읽지 않으면 TCP 버퍼가 차서 송신이 멈출 수 있다.
        var receive = ReadLinesAsync(conn.ClientSide.GetStream(), lineCount, cts.Token);

        // 출발선: 모든 송신이 동시에 시작되게 한다. 그냥 호출하면 앞 호출이 동기로 끝나 경합이 안 생긴다.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sends = Enumerable.Range(0, lineCount)
            .Select(i => Task.Run(async () =>
            {
                await start.Task;
                await session.SendLineAsync(new string((char)('A' + i), lineLength), cts.Token);
            }))
            .ToArray();
        start.SetResult();
        await Task.WhenAll(sends);

        var lines = await receive;
        Assert.Equal(lineCount, lines.Count);
        Assert.All(lines, line =>
        {
            Assert.Equal(lineLength, line.Length);
            Assert.True(line.All(c => c == line[0]), $"섞인 줄: {line}");
        });
        Assert.Equal(lineCount, lines.Select(l => l[0]).Distinct().Count());   // 빠진 줄·중복 줄 없음
    }

    // T3. 닫힌 연결에 대한 첫 쓰기는 OS 버퍼에 들어가 성공할 수 있다. RST를 받은 뒤부터 실패하므로 여러 번 보낸다.
    [Fact]
    public async Task Send_after_peer_closed_does_not_throw()
    {
        using var cts = new CancellationTokenSource(Timeout);
        await using var conn = await LoopbackConnection.CreateAsync(cts.Token);
        await using var session = new Session(conn.ServerSide.GetStream());
        conn.ClientSide.Dispose();

        var ex = await Record.ExceptionAsync(async () =>
        {
            for (var i = 0; i < 20; i++)
            {
                await session.SendLineAsync($"DATA,{i}", cts.Token);
            }
        });

        Assert.Null(ex);
    }

    // T4. 한 줄 = 한 메시지. 줄바꿈이 섞이면 받는 쪽에서 메시지가 둘로 갈라진다.
    [Theory]
    [InlineData("A\nB")]
    [InlineData("A\rB")]
    [InlineData("HELLO\n")]
    public async Task Send_rejects_line_containing_newline(string line)
    {
        using var cts = new CancellationTokenSource(Timeout);
        await using var conn = await LoopbackConnection.CreateAsync(cts.Token);
        await using var session = new Session(conn.ServerSide.GetStream());

        await Assert.ThrowsAsync<ArgumentException>(() => session.SendLineAsync(line, cts.Token));
    }

    // T4b. 취소는 끊김과 다른 신호다. 삼키지 않고 호출자에게 올린다.
    [Fact]
    public async Task Send_with_canceled_token_throws_OperationCanceled()
    {
        using var cts = new CancellationTokenSource(Timeout);
        await using var conn = await LoopbackConnection.CreateAsync(cts.Token);
        await using var session = new Session(conn.ServerSide.GetStream());
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => session.SendLineAsync("HELLO", canceled.Token));
    }

    [Fact]
    public async Task Send_after_dispose_does_not_throw()
    {
        using var cts = new CancellationTokenSource(Timeout);
        await using var conn = await LoopbackConnection.CreateAsync(cts.Token);
        var session = new Session(conn.ServerSide.GetStream());
        await session.DisposeAsync();

        var ex = await Record.ExceptionAsync(() => session.SendLineAsync("HELLO", cts.Token));

        Assert.Null(ex);
        Assert.True(session.Closed.IsCancellationRequested);
    }

    private static async Task<List<string>> ReadLinesAsync(Stream stream, int count, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var lines = new List<string>();
        while (lines.Count < count)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line is null)
            {
                break;
            }

            lines.Add(line);
        }
        return lines;
    }

    // T5. 받은 줄을 순서대로 넘긴다. \r\n도 한 줄로 끊긴다 (ICD 2장).
    [Fact]
    public async Task Receive_loop_delivers_lines_in_order()
    {
        using var cts = new CancellationTokenSource(Timeout);
        await using var conn = await LoopbackConnection.CreateAsync(cts.Token);
        await using var session = new Session(conn.ServerSide.GetStream());
        var received = new List<string>();

        var loop = session.RunReceiveLoopAsync(line =>
        {
            received.Add(line);
            return Task.CompletedTask;
        }, cts.Token);

        await conn.ClientSide.GetStream().WriteAsync(Encoding.ASCII.GetBytes("A\nB\r\nC\n"), cts.Token);
        conn.ClientSide.Dispose();          // 상대가 닫아야 루프가 끝난다
        await loop.WaitAsync(Timeout);

        Assert.Equal(["A", "B", "C"], received);
    }

    // T6. 상대가 닫으면(EOF) 루프가 끝나고 Closed가 취소된다.
    [Fact]
    public async Task Receive_loop_ends_when_peer_closes()
    {
        using var cts = new CancellationTokenSource(Timeout);
        await using var conn = await LoopbackConnection.CreateAsync(cts.Token);
        await using var session = new Session(conn.ServerSide.GetStream());

        var loop = session.RunReceiveLoopAsync(_ => Task.CompletedTask, cts.Token);
        conn.ClientSide.Dispose();

        var ex = await Record.ExceptionAsync(() => loop.WaitAsync(Timeout));

        Assert.Null(ex);                                  // TimeoutException이면 EOF를 못 알아챈 것
        Assert.True(session.Closed.IsCancellationRequested);
    }

    // T7. 취소하면 예외 없이 끝나고 Closed가 취소된다.
    [Fact]
    public async Task Receive_loop_stops_on_cancel_without_throwing()
    {
        using var cts = new CancellationTokenSource(Timeout);
        await using var conn = await LoopbackConnection.CreateAsync(cts.Token);
        await using var session = new Session(conn.ServerSide.GetStream());
        using var stop = new CancellationTokenSource();

        var loop = session.RunReceiveLoopAsync(_ => Task.CompletedTask, stop.Token);
        stop.Cancel();                                    // 상대는 연결을 열어 둔 채

        var ex = await Record.ExceptionAsync(() => loop.WaitAsync(Timeout));

        Assert.Null(ex);
        Assert.True(session.Closed.IsCancellationRequested);
    }
}
