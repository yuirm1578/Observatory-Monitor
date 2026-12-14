using System.Net;
using System.Net.Sockets;

namespace Telescope.Simulator.Tests.Net;

/// 루프백에서 서로 연결된 소켓 한 쌍. Server 쪽 스트림을 Session에 넘기고, Client 쪽으로 검증한다.
/// 포트 0(OS가 빈 포트 선택)이라 병렬 테스트 클래스나 실행 중인 시뮬레이터(5000)와 충돌하지 않는다.
/// NoDelay는 건드리지 않는다: 실제 실행과 같은 소켓 설정에서 테스트하기 위해서다.
public sealed class LoopbackConnection : IAsyncDisposable
{
    public TcpClient ServerSide { get; }
    public TcpClient ClientSide { get; }

    private LoopbackConnection(TcpClient server, TcpClient client)
    {
        ServerSide = server;
        ClientSide = client;
    }

    public static async Task<LoopbackConnection> CreateAsync(CancellationToken ct)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient();
        Task<TcpClient>? acceptTask = null;
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            acceptTask = listener.AcceptTcpClientAsync(ct).AsTask();   // connect 전에 accept 대기를 걸어 둔다
            await client.ConnectAsync(IPAddress.Loopback, port, ct);
            var server = await acceptTask;
            return new LoopbackConnection(server, client);
        }
        catch
        {
            // 중간에 실패·취소되면 만든 소켓을 남기지 않는다.
            client.Dispose();
            listener.Stop();   // 대기 중인 accept를 끝낸다
            if (acceptTask is not null)
            {
                try { (await acceptTask).Dispose(); }   // connect 직후 실패했다면 accept는 성공했을 수 있다
                catch { /* accept도 실패·취소: 정리할 것 없음 */ }
            }
            throw;
        }
        finally
        {
            listener.Stop();   // 이미 맺어진 연결은 유지된다 (두 번 불러도 안전)
        }
    }

    public ValueTask DisposeAsync()
    {
        ClientSide.Dispose();
        ServerSide.Dispose();
        return ValueTask.CompletedTask;
    }
}
