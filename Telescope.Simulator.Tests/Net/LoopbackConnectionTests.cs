using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Telescope.Simulator.Tests.Net;

/// 통합 테스트 도우미 자체를 검증한다. 도우미가 틀리면 Session·Host 테스트가 엉뚱한 이유로 실패한다.
public class LoopbackConnectionTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task CreateAsync_returns_connected_pair()
    {
        using var cts = new CancellationTokenSource(Timeout);

        await using var conn = await LoopbackConnection.CreateAsync(cts.Token);

        Assert.True(conn.ServerSide.Connected);
        Assert.True(conn.ClientSide.Connected);

        // 서로가 서로의 상대편인지: 서버가 본 원격 포트 = 클라이언트의 로컬 포트
        var serverRemote = (IPEndPoint)conn.ServerSide.Client.RemoteEndPoint!;
        var clientLocal = (IPEndPoint)conn.ClientSide.Client.LocalEndPoint!;
        Assert.Equal(clientLocal.Port, serverRemote.Port);
        Assert.True(IPAddress.IsLoopback(serverRemote.Address));
    }

    [Fact]
    public async Task Bytes_flow_in_both_directions()
    {
        using var cts = new CancellationTokenSource(Timeout);
        await using var conn = await LoopbackConnection.CreateAsync(cts.Token);
        var server = conn.ServerSide.GetStream();
        var client = conn.ClientSide.GetStream();

        await client.WriteAsync(Encoding.ASCII.GetBytes("PING\n"), cts.Token);
        Assert.Equal("PING\n", await ReadExactlyAsciiAsync(server, 5, cts.Token));

        await server.WriteAsync(Encoding.ASCII.GetBytes("PONG\n"), cts.Token);
        Assert.Equal("PONG\n", await ReadExactlyAsciiAsync(client, 5, cts.Token));
    }

    [Fact]
    public async Task Pairs_created_in_parallel_use_distinct_ports()
    {
        using var cts = new CancellationTokenSource(Timeout);

        var conns = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => LoopbackConnection.CreateAsync(cts.Token)));
        try
        {
            var serverPorts = conns
                .Select(c => ((IPEndPoint)c.ServerSide.Client.LocalEndPoint!).Port)
                .ToList();
            Assert.Equal(serverPorts.Count, serverPorts.Distinct().Count());
        }
        finally
        {
            foreach (var c in conns)
            {
                await c.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task Client_dispose_is_seen_as_EOF_on_server_side()
    {
        using var cts = new CancellationTokenSource(Timeout);
        await using var conn = await LoopbackConnection.CreateAsync(cts.Token);
        var server = conn.ServerSide.GetStream();

        conn.ClientSide.Dispose();   // T6(상대가 끊음)가 기대는 동작: FIN → 0바이트 읽기

        var buffer = new byte[16];
        var read = await server.ReadAsync(buffer, cts.Token);
        Assert.Equal(0, read);
    }

    [Fact]
    public async Task CreateAsync_with_canceled_token_throws_OperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => LoopbackConnection.CreateAsync(cts.Token));
    }

    private static async Task<string> ReadExactlyAsciiAsync(Stream stream, int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        await stream.ReadExactlyAsync(buffer, ct);
        return Encoding.ASCII.GetString(buffer);
    }
}
