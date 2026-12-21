using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Telescope.Simulator.Tests;

/// SimulatorHost를 실제 소켓으로 띄워서 확인한다. 포트 0(OS가 고름)과 DATA 주기 50 ms를 쓴다.
public class SimulatorHostTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TestInterval = TimeSpan.FromMilliseconds(50);

    private static readonly string[] DataKeys =
        ["TEMP=", "HUM=", "WIND=", "ALT=", "AZ=", "STATE=", "DOME=", "ILK="];

    // T8. Core 파서를 쓰지 않고 원시 바이트로 본다. ReadLineAsync는 \r을 지워서 CRLF 실수를 못 잡는다.
    [Fact]
    public async Task Host_sends_DATA_lines_to_connected_client()
    {
        using var cts = new CancellationTokenSource(Timeout);
        var host = new SimulatorHost(new Options(Port: 0, Seed: 42, CcdDrift: 0.02), TestInterval);
        host.Start();
        var run = host.RunAsync(cts.Token);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, host.Port, cts.Token);

            var raw = await ReadRawLinesAsync(client.GetStream(), 2, cts.Token);

            Assert.DoesNotContain('\r', raw);
            var lines = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.True(lines.Length >= 2, $"받은 줄 수: {lines.Length}");
            Assert.All(lines, line =>
            {
                Assert.StartsWith("DATA,", line, StringComparison.Ordinal);
                foreach (var key in DataKeys)
                {
                    Assert.Contains(key, line, StringComparison.Ordinal);
                }
            });
        }
        finally
        {
            await StopAsync(cts, run);
        }
    }

    // T9. ICD 2장 동시 1접속: 첫 접속이 살아 있는 동안 두 번째 접속은 바로 닫힌다 (FIN → 0바이트 읽기).
    [Fact]
    public async Task Second_client_is_closed_immediately()
    {
        using var cts = new CancellationTokenSource(Timeout);
        var host = new SimulatorHost(new Options(Port: 0, Seed: 42, CcdDrift: 0.02), TestInterval);
        host.Start();
        var run = host.RunAsync(cts.Token);
        try
        {
            using var first = new TcpClient();
            await first.ConnectAsync(IPAddress.Loopback, host.Port, cts.Token);
            // DATA 한 줄을 받아 두면 첫 세션이 시작된 것이 확실하다. 이 뒤로 first는 닫지 않는다.
            await ReadRawLinesAsync(first.GetStream(), 1, cts.Token);

            using var second = new TcpClient();
            await second.ConnectAsync(IPAddress.Loopback, host.Port, cts.Token);

            var buffer = new byte[256];
            var read = await second.GetStream().ReadAsync(buffer, cts.Token);   // 5초 안에 안 오면 취소로 실패

            Assert.Equal(0, read);
        }
        finally
        {
            await StopAsync(cts, run);
        }
    }

    // \n을 count개 받을 때까지 읽어서 받은 그대로(ASCII) 돌려준다.
    private static async Task<string> ReadRawLinesAsync(NetworkStream stream, int count, CancellationToken ct)
    {
        var received = new StringBuilder();
        var buffer = new byte[256];
        var newlines = 0;
        while (newlines < count)
        {
            var read = await stream.ReadAsync(buffer, ct);
            if (read == 0)
            {
                throw new IOException($"줄 {count}개를 받기 전에 연결이 닫혔습니다. 받은 내용: {received}");
            }

            var chunk = Encoding.ASCII.GetString(buffer, 0, read);
            received.Append(chunk);
            newlines += chunk.Count(c => c == '\n');
        }

        return received.ToString();
    }

    private static async Task StopAsync(CancellationTokenSource cts, Task run)
    {
        await cts.CancelAsync();
        await run;   // RunAsync는 취소를 받으면 listener를 멈추고 세션을 기다린 뒤 끝난다
    }
}
