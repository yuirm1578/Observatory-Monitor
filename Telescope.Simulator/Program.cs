using System.Net;
using System.Net.Sockets;
using System.Text;
using Telescope.Simulator;

// M1 블록 1 범위: 접속을 받아서 1초마다 DATA 한 줄을 보낸다. (명령 처리는 M2)
Options options;
try
{
    options = Options.Parse(args);
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine("사용법: Telescope.Simulator [--port 5000] [--seed N] [--ccd-drift 0.02] [--scenario normal|storm|ccd-fault]");
    return 1;
}

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true; // 프로세스를 바로 죽이지 않고 정리 후 종료
    cts.Cancel();
};

try
{
    var host = new SimulatorHost(options, TimeSpan.FromSeconds(1));
    host.Start();

    Console.WriteLine($"[sim] listening on :{options.Port}  seed={options.Seed}  ccd-drift={options.CcdDrift}  scenario={options.Scenario}");
    Console.WriteLine("[sim] Ctrl+C 로 종료");

    await host.RunAsync(cts.Token);
}
catch (SocketException ex)
{
    Console.Error.WriteLine($"포트 {options.Port}을 열 수 없습니다: {ex.Message}");
    return 1;
}

catch (OperationCanceledException)
{
    // Ctrl+C
}
finally
{

}

Console.WriteLine("[sim] 종료");
return 0;
