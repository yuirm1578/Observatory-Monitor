using System.Text;

namespace Telescope.Simulator.Net;

/// 연결 하나. 모든 송신은 SendLineAsync 한 곳을 지나며 한 줄씩 직렬화된다(ICD 2장: ASCII, 줄 끝 LF).
public sealed class Session : IAsyncDisposable
{
    private readonly Stream _stream;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _closed = new();
    private bool _disposed;          // _writeLock 안에서만 읽고 쓴다
    private bool _sendFailureLogged;

    /// 세션이 끝나면(Dispose, 2-3부터는 수신 루프 종료도) 취소된다. DATA 루프 등을 여기에 묶는다.
    public CancellationToken Closed => _closed.Token;

    public Session(Stream stream)
    {
        _stream = stream;
        // leaveOpen: 정리 순서를 Session이 정한다 (DisposeAsync 참고).
        _reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        _writer = new StreamWriter(stream, Encoding.ASCII, bufferSize: -1, leaveOpen: true)
        {
            NewLine = "\n",      // Windows 기본값은 "\r\n"
            AutoFlush = false,   // 줄 하나를 쓴 뒤 직접 Flush: 한 줄이 한 번에 나간다
        };
    }

    public async Task SendLineAsync(string line, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.AsSpan().IndexOfAny('\r', '\n') >= 0)
        {
            throw new ArgumentException("한 줄에 줄바꿈 문자를 넣을 수 없습니다.", nameof(line));
        }

        await _writeLock.WaitAsync(ct);   // try 바깥: 획득하지 못했으면 Release하면 안 된다
        try
        {
            if (_disposed)
            {
                return;        // 닫힌 세션: 끊긴 연결과 같게 조용히 버린다
            }

            await WriteLineCoreAsync(line, ct);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // 상대가 끊은 연결. 수신 쪽이 끊김을 감지해 세션을 정리하므로 여기서는 삼킨다.
            if (!_sendFailureLogged)
            {
                _sendFailureLogged = true;
                Console.WriteLine($"[sim] 송신 실패(연결 끊김): {ex.Message}");
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// 실제 쓰기. 호출자가 _writeLock을 잡고 있어야 한다. Step 4(ACK를 EVT보다 먼저)에서 재사용한다.
    private async Task WriteLineCoreAsync(string line, CancellationToken ct)
    {
        await _writer.WriteLineAsync(line.AsMemory(), ct);
        await _writer.FlushAsync(ct);
    }

    /// 받은 줄을 순서대로 onLine에 넘긴다. 끝나면(EOF·끊김·취소) Closed를 취소한다.
    /// 예외를 밖으로 던지지 않는다. 루프가 끝났다는 것 자체가 종료 신호다.
    public async Task RunReceiveLoopAsync(Func<string, Task> onLine, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                string? line = await _reader.ReadLineAsync(ct);  // \r 제거는 ReadLineAsync가 해 줌 (ICD 2장)
                if (line is null) { break; }              // 상대가 닫음
                await onLine(line);
            }

        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (OperationCanceledException) { }
        finally
        {
            _closed.Cancel();
        }
    }
    public async ValueTask DisposeAsync()
    {
        _closed.Cancel();

        // 1) 스트림을 먼저 닫는다: 막혀 있던 쓰기가 예외로 즉시 끝난다.
        _stream.Dispose();

        // 2) 진행 중인 송신이 끝나기를 기다린 뒤 writer를 정리한다.
        //    송신 도중 writer를 Dispose하면 InvalidOperationException이 날 수 있다.
        await _writeLock.WaitAsync();
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try { _writer.Dispose(); } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
            _reader.Dispose();
        }
        finally
        {
            _writeLock.Release();   // 뒤늦은 송신이 기다리다 멈추지 않게 돌려준다 (_disposed를 보고 바로 반환)
        }
        // _writeLock·_closed는 Dispose하지 않는다: 기다리는 쪽이 ObjectDisposedException을 받고,
        // Closed 토큰을 Dispose 뒤에 읽으면 예외가 난다. 둘 다 대기 핸들을 쓰지 않아 정리할 자원이 없다.
    }
}
