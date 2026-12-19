using Observatory.Core.Connection;
using Observatory.Core.Protocol;
using Observatory.Monitor.Wpf.Mvvm;
using System.Diagnostics;
using System.Windows;

namespace Observatory.Monitor.Wpf.ViewModels;

sealed class MainViewModel : ObservableObject
{
    // view와 연결
    public RelayCommand ConnectCommand { get; }
    private CancellationTokenSource? _cts;
    private readonly DeviceConnection _deviceConnection = new DeviceConnection();
    private const string Host = "127.0.0.1";
    private const int Port = 5000;
    public MainViewModel()
    {
        ConnectCommand = new RelayCommand(Connect, () => _cts is null);
        _deviceConnection.LineReceived += OnLineReceived;   // 핸들러 시그니처는 Core의 델리게이트에 맞출 것
        _deviceConnection.StateChanged += OnStateChanged;
    }

    private async void Connect()
    {
        Debug.WriteLine("Connect 호출");

        if (_cts is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        ConnectCommand.RaiseCanExecuteChanged();
        // ConnectionState 갱신 (Core가 상태 이벤트를 주는지 확인)
        //_deviceConnection.SetState(_connectionState);
        try
        {
            await _deviceConnection.RunAsync(Host, Port, _cts.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            var reason = $"unexpected error: {ex.GetType().Name}: {ex.Message}";
            //_deviceConnection.SetState(_connectionState, reason);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            // 상태를 Disconnected로
            //_deviceConnection.SetState(ConnectionState.Disconnected);
            ConnectCommand.RaiseCanExecuteChanged();
        }
    }

    private void OnLineReceived(string line) // UI스레드
    {
        System.Diagnostics.Debug.WriteLine(
            $"UI스레드? {Application.Current.Dispatcher.CheckAccess()} / 스레드 {Environment.CurrentManagedThreadId}");
        // DataLineParser로 파싱 - Temp, Hum, Wind, Alt, Az 갱신
        if (DataLineParser.TryParse(line, out TelemetrySample? sample, out string? error))
        {
            Temp = sample.TemperatureC;
            Hum = sample.HumidityPercent;
            Wind = sample.WindSpeedMps;
            Alt = sample.AltitudeDeg;
            Az = sample.AzimuthDeg;
        }
        else
        {
            Debug.WriteLine($"파싱 실패: {error} / {line}");
        }
    }

    private void OnStateChanged(ConnectionState state, string? reason) //// UI스레드
    {
        System.Diagnostics.Debug.WriteLine(
                $"UI스레드? {Application.Current.Dispatcher.CheckAccess()} / 스레드 {Environment.CurrentManagedThreadId}");
        ConnectionState = state;       // 프로퍼티: SetProperty → PropertyChanged → 화면 갱신
        Debug.WriteLine($"상태 변경: {state} / 이유: {reason}");
    }
    public void Shutdown() => _cts?.Cancel();

    private ConnectionState _connectionState = ConnectionState.Disconnected;
    public ConnectionState ConnectionState
    {
        get => _connectionState;
        set => SetProperty(ref _connectionState, value);
    }

    private double _temp;
    public double Temp
    {
        get => _temp;
        set => SetProperty(ref _temp, value);
    }

    private int _hum;
    public int Hum
    {
        get => _hum;
        set => SetProperty(ref _hum, value);
    }

    private double _wind;
    public double Wind
    {
        get => _wind;
        set => SetProperty(ref _wind, value);
    }

    private double _alt;

    public double Alt
    {
        get => _alt;
        set => SetProperty(ref _alt, value);
    }
    private double _az;
    public double Az
    {
        get => _az;
        set => SetProperty(ref _az, value);
    }
}
