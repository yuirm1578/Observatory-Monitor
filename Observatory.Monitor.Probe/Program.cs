// 구독하는 쪽
using Observatory.Core.Connection;

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;   // Ctrl+C로 프로세스가 바로 죽는 걸 막고
    cts.Cancel();      // 대신 취소(중지) 신호를 보냄
};

var conn = new DeviceConnection();
conn.StateChanged += (s, reason) => Console.WriteLine($"[상태] {s} {reason}");
conn.LineReceived += line => Console.WriteLine($"[수신] {line}");  // += 가 구독
// TODO: 마지막 단계에서 여기서 DataLineParser로 파싱해 출력

await conn.RunAsync("127.0.0.1", 5000, cts.Token);  // 끝날 때까지 대기 (예외도 여기서 받음)
Console.WriteLine("Probe 종료");
