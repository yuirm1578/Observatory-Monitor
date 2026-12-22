using Observatory.Core.Connection;
using System.Net.Sockets;
using System.Text;

namespace Observatory.Core.Tests.Connection;

/// <summary><see cref="DeviceConnection.SendLineAsync"/>: 줄 형식(ICD 2장), 동시 송신 직렬화, 연결 전·후의 예외.</summary>
public class DeviceConnectionSendTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task SendLineAsync_sends_LF_terminated_ASCII()
    {
        using var cts = new CancellationTokenSource(Timeout);
        using var server = new FakeServer();
        await using var link = await ConnectedLink.OpenAsync(server, cts.Token);

        await link.Connection.SendLineAsync("HELLO", cts.Token);
        await link.StopClientAsync();   // 클라이언트가 닫혀야 서버가 끝(EOF)까지 읽을 수 있다

        // ReadLineAsync는 \r\n도 \n도 똑같이 지워 버리므로 원시 바이트로 비교한다.
        var received = await ReadToEndAsync(link.ServerSide.GetStream(), cts.Token);
        Assert.Equal("HELLO\n"u8.ToArray(), received);
    }

    [Fact]
    public async Task Concurrent_sends_do_not_corrupt_lines()
    {
        const int senderCount = 50;
        const int linesPerSender = 20;   // 한 줄씩만 보내면 락이 없어도 우연히 통과할 때가 있다
        using var cts = new CancellationTokenSource(Timeout);
        using var server = new FakeServer();
        await using var link = await ConnectedLink.OpenAsync(server, cts.Token);

        // 줄마다 글자와 길이가 달라서, 섞이거나 잘리면 원래 줄과 같을 수 없다.
        var lines = Enumerable.Range(0, senderCount * linesPerSender)
            .Select(i => $"LINE{i:D4}," + new string((char)('A' + (i % 26)), 20 + (i % 50 * 4)))
            .ToArray();

        var receiving = ReadLinesAsync(link.ServerSide.GetStream(), lines.Length, cts.Token);   // 읽기를 먼저 시작

        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var senders = lines
            .Chunk(linesPerSender)
            .Select(chunk => Task.Run(async () =>
            {
                await startGate.Task.WaitAsync(cts.Token);
                foreach (var line in chunk)
                {
                    await link.Connection.SendLineAsync(line, cts.Token);
                }
            }))
            .ToArray();
        startGate.SetResult();

        await Task.WhenAll(senders);
        var received = await receiving;

        // 동시에 보냈으므로 도착 순서는 정해져 있지 않다. 줄의 내용과 개수만 본다.
        Assert.Equal(lines.Order(StringComparer.Ordinal), received.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("A\nB")]
    [InlineData("A\rB")]
    public async Task Send_rejects_line_containing_newline(string line)
    {
        var connection = new DeviceConnection();

        await Assert.ThrowsAsync<ArgumentException>(() => connection.SendLineAsync(line, CancellationToken.None));
    }

    [Fact]
    public async Task Send_before_connect_throws_InvalidOperation()
    {
        var connection = new DeviceConnection();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => connection.SendLineAsync("HELLO", CancellationToken.None));
    }

    /// <summary>RunAsync가 끝나면 writer가 정리되어 있으므로, 그 뒤의 송신은 연결 전과 같은 예외다.</summary>
    [Fact]
    public async Task Send_after_server_closed_throws_InvalidOperation()
    {
        using var cts = new CancellationTokenSource(Timeout);
        using var server = new FakeServer();
        await using var link = await ConnectedLink.OpenAsync(server, cts.Token);

        link.ServerSide.Dispose();
        await link.Run.WaitAsync(cts.Token);

        Assert.Equal(ConnectionState.Disconnected, link.Connection.State);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => link.Connection.SendLineAsync("HELLO", cts.Token));
    }

    private static async Task<byte[]> ReadToEndAsync(NetworkStream stream, CancellationToken ct)
    {
        using var received = new MemoryStream();
        await stream.CopyToAsync(received, ct);
        return received.ToArray();
    }

    private static async Task<List<string>> ReadLinesAsync(NetworkStream stream, int count, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var lines = new List<string>();
        while (lines.Count < count && await reader.ReadLineAsync(ct) is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    /// <summary>FakeServer에 접속해 Connected까지 간 DeviceConnection과 서버 쪽 소켓 한 쌍.</summary>
    private sealed class ConnectedLink : IAsyncDisposable
    {
        private readonly CancellationTokenSource _runCts;

        private ConnectedLink(DeviceConnection connection, Task run, TcpClient serverSide, CancellationTokenSource runCts)
        {
            Connection = connection;
            Run = run;
            ServerSide = serverSide;
            _runCts = runCts;
        }

        public DeviceConnection Connection { get; }

        /// <summary>RunAsync의 Task. 끝나면 연결 정리까지 끝난 것이다.</summary>
        public Task Run { get; }

        public TcpClient ServerSide { get; }

        public static async Task<ConnectedLink> OpenAsync(FakeServer server, CancellationToken ct)
        {
            var connection = new DeviceConnection();
            var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            connection.StateChanged += (state, reason) =>
            {
                if (state == ConnectionState.Connected)
                {
                    connected.TrySetResult();
                }
                else if (state != ConnectionState.Connecting)
                {
                    // 접속에 실패하면 5초를 기다리지 않고 사유와 함께 바로 실패한다.
                    connected.TrySetException(new InvalidOperationException($"{state}: {reason}"));
                }
            };

            var runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var run = connection.RunAsync("127.0.0.1", server.Port, runCts.Token);
            var serverSide = await server.AcceptAsync(ct);
            await connected.Task.WaitAsync(ct);
            return new ConnectedLink(connection, run, serverSide, runCts);
        }

        /// <summary>클라이언트 쪽에서 연결을 끝내고 정리될 때까지 기다린다.</summary>
        public async Task StopClientAsync()
        {
            await _runCts.CancelAsync();
            await Run.WaitAsync(Timeout);
        }

        public async ValueTask DisposeAsync()
        {
            await StopClientAsync();
            ServerSide.Dispose();
            _runCts.Dispose();
        }
    }
}
