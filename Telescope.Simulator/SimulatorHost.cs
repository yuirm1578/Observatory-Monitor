using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using Telescope.Simulator.Net;

namespace Telescope.Simulator;

public sealed class SimulatorHost(Options options, TimeSpan dataInterval) : IDisposable
{
    // 실행 1초, 테스트 50 ms
    Options _options = options;
    TimeSpan _dataInterval = dataInterval;
    TcpListener? _listener;

    // Start 뒤 실제 포트 (Options.Port가 0이면 OS가 고름)
    public int Port { get; private set; }

    // listener.Start() + Port 채우기

    public void Start()
    {
        _listener = new TcpListener(IPAddress.Loopback, _options.Port);

        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;

    }

    // accept 루프. Start 안 했으면 InvalidOperationException
    public async Task RunAsync(CancellationToken ct)
    {
        if (_listener is null)
        {
            throw new InvalidOperationException("SimulatorHost is not started.");
        }

        Task? session = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(ct);

                // ICD 2장: 동시 1 클라이언트. 이미 접속 중이면 새 접속은 즉시 close.
                if (session is { IsCompleted: false })
                {
                    Console.WriteLine($"[sim] 접속 거절 {client.Client.RemoteEndPoint} (이미 접속 중)");
                    client.Close();
                    continue;
                }

                // 접속마다 모델을 새로 만든다 → 같은 --seed면 매 접속이 같은 값 순서를 보낸다.
                session = RunSessionAsync(client, new DeviceModel(_options.Seed, _options.CcdDrift, _options.Scenario), ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Ctrl+C
        }
        finally
        {
            _listener.Stop();
            if (session is not null)
            {
                try { await session; } catch { /* 종료 중 오류는 무시 */ }
            }
        }
    }

    // DATA와 ACK가 같은 스트림에 동시에 쓰게됨
    private async Task RunSessionAsync(TcpClient client, DeviceModel model, CancellationToken ct)
    {
        var remote = client.Client.RemoteEndPoint;
        using var _ = client;
        Console.WriteLine($"[sim] 접속 {remote}");

        try
        {
            await using var session = new Session(client.GetStream());

            // 잔여 데이터를 끝까지 읽거나 비워내는 비동기 메서드
            var receive = session.RunReceiveLoopAsync(line =>
            {
                Console.WriteLine($"RX {line}");   // A2: 받은 줄을 찍기만 한다
                return Task.CompletedTask;          // 비동기 작업이 없으니 끝난 Task를 돌려준다
            }
            , ct);


            using var timer = new PeriodicTimer(_dataInterval); // DATA 주기 1초 (ICD 4장)
            while (true)
            {
                var tick = timer.WaitForNextTickAsync(ct).AsTask();
                if (await Task.WhenAny(tick, receive) == receive)
                {
                    break;   // 끊김이 먼저 오면 즉시 종료
                }

                if (!await tick)
                {
                    break;
                }

                var line = model.Step().ToDataLine();
                //await stream.WriteAsync(Encoding.ASCII.GetBytes(line + "\n"), ct);
                await session.SendLineAsync(line, ct); //networkStream이라 바이트로 변경
                Console.WriteLine($"TX {line}");
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }          // 상대가 끊음
        catch (ObjectDisposedException) { }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sim] 세션 오류: {ex}");
        }
        finally
        {
            Console.WriteLine($"[sim] 접속 종료 {remote}");
        }
    }

    public void Dispose()
    {
        _listener?.Stop();
        throw new NotImplementedException();
    }


    //테스트가 Start() 직후 Port를 읽고 접속할 수 있다. TCS로 알리는 방법보다 단순하다.// accept 루프. Start 안 했으면 InvalidOperationException
}
