using System.Net.Sockets;
using System.Text;

namespace Observatory.Core.Connection;

public sealed class DeviceConnection
{
    public event Action<string>? LineReceived;
    public event Action<ConnectionState, string?>? StateChanged; // (상태, 사유)

    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;

    /// 접속 → 읽기 루프 → 정리. 끝나면 반환을 수행한다. 반환된 Task가 곧 연결의 수명이다.
    /// 취소는 호출자가 넘긴 CancellationToken으로 작동한다.
    // 한번에 처리하는 이유는 시작·중지용 내부 Task와 CTS를 따로 관리하지 않아도 되기 때문
    public async Task RunAsync(string host, int port, CancellationToken ct)
    {
        // 1: State가 Disconnected가 아니면 예외 (연결 버튼 두 번 방어)
        if (State == ConnectionState.Connected || State == ConnectionState.Connecting)
        {
            throw new InvalidOperationException("Already connected.");
        }
        // 2: SetState(Connecting)
        SetState(ConnectionState.Connecting);

        var finalState = ConnectionState.Disconnected;
        string? reason = null;

        try
        {
            // using을 사용해야 사용 후 정리됨.
            // 3: TcpClient 생성 + ConnectAsync(host, port, ct)
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, ct);      // 여기서 실패하면 SocketException


            // 5: NetworkStream → StreamReader (// ICD 프레이밍: LF 종단, CR 제거 → ReadLineAsync 동작과 일치)
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);

            await _writeLock.WaitAsync(ct);
            try
            {
                _writer = new StreamWriter(stream, Encoding.ASCII, leaveOpen: true)
                {
                    NewLine = "\n",
                    AutoFlush = false
                };
            }
            finally
            {
                _writeLock.Release();
            }

            // 4: SetState(Connected)
            SetState(ConnectionState.Connected);

            // 6: while 루프에서 ReadLineAsync → null이면 break
            while (true)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line is null)                            // 상대가 닫음
                {
                    reason = "server closed the connection";
                    break;
                }
                LineReceived?.Invoke(line);
            }
        }
        // 7: 예외별로 최종 상태·사유 결정, 마지막에 상태를 한 번만 통지
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            reason = "user canceled";
        }
        catch (OperationCanceledException) // CancelAfter
        {
            finalState = ConnectionState.Faulted;
            reason = "connect timeout";
        }
        catch (IOException ex)      // 통신 중 끊김
        {
            finalState = ConnectionState.Faulted;
            reason = $"connection lost: {ex.Message}";   // 문구는 원래 것으로
        }
        catch (SocketException ex)                           // 접속 자체가 실패
        {
            finalState = ConnectionState.Faulted;
            reason = $"connection failed: {ex.SocketErrorCode}";
        }
        // 위 경우 외의 예외 처리
        // 예를 들어
        //LineReceived 구독자가 예외를 던짐 (나중에 ViewModel 버그 등)
        //→ using이 소켓은 정리함
        //→ 하지만 State는 Connected 그대로
        //→ 다음 RunAsync 호출 시 "Already connected" 예외 → 재접속 불가
        catch (Exception ex)   // 반드시 맨 마지막
        {
            finalState = ConnectionState.Faulted;
            reason = $"unexpected error: {ex.GetType().Name}: {ex.Message}";
            throw;
        }
        finally
        {
            await _writeLock.WaitAsync(CancellationToken.None);
            try
            {
                _writer?.Dispose();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // 이미 끊긴 연결이라 무시
            }
            finally
            {
                _writer = null;
                _writeLock.Release();       // 반납
            }

            SetState(finalState, reason);
        }
    }

    public void SetState(ConnectionState s, string? reason = null)
    {
        // 상태가 바뀌지 않았으면 통지하지 않음. (연속으로 같은 상태가 들어올 수 있음)
        if (State == s)
        {
            return;
        }

        State = s;
        // 이벤트에 구독자가 없으면 null인 델리게이트는 nullreferenceException
        //?.Invoke는 구독자가 없으면 그냥 무시하고 넘어감. 예외 없음
        // <=> if (LineReceived != null) LineReceived(line);
        StateChanged?.Invoke(s, reason);
    }

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private StreamWriter? _writer;              // 연결된 동안만 값이 있다. _writeLock 안에서만 읽고 쓴다

    /// ICD 2장: ASCII, 줄 끝 LF. 연결 전이거나 정리된 뒤면 InvalidOperationException, 끊기는 도중이면 IOException.
    public async Task SendLineAsync(string line, CancellationToken ct)
    {
        if (line.Contains('\r') || line.Contains('\n'))
        {
            throw new ArgumentException("Line must not contain CR or LF.", nameof(line));
        }

        await _writeLock.WaitAsync(ct);

        try
        {
            if (_writer == null)
            {
                throw new InvalidOperationException("Not connected.");
            }

            await _writer.WriteLineAsync(line.AsMemory(), ct);
            await _writer.FlushAsync(ct);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            throw new IOException("Failed to write line.", ex);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
