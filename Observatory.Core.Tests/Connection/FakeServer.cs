using System.Net;
using System.Net.Sockets;

namespace Observatory.Core.Tests.Connection;

/// <summary>
/// 시뮬레이터 대신 쓰는 루프백 서버. 접속만 받고, 무엇을 읽고 보낼지는 테스트가 정한다.
/// 포트 0(OS가 빈 포트 선택)이라 병렬 테스트나 실행 중인 시뮬레이터(5000)와 충돌하지 않는다.
/// </summary>
internal sealed class FakeServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    public FakeServer()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
    }

    public int Port { get; }

    /// <summary>클라이언트 하나를 받는다. 돌려준 <see cref="TcpClient"/>는 부른 쪽이 닫는다.</summary>
    public async Task<TcpClient> AcceptAsync(CancellationToken ct) => await _listener.AcceptTcpClientAsync(ct);

    public void Dispose() => _listener.Dispose();
}
