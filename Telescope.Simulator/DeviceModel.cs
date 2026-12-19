using System.Globalization;
using Telescope.Simulator.StateMachine;

namespace Telescope.Simulator;

/// <summary>한 시점의 장비 상태 (PROTOCOL.md 4장 DATA 필드).</summary>
public sealed record Sample(
    double Temp, int Hum, double Wind, double Alt, double Az,
    string State, string Dome, int Ilk)
{
    /// <summary>DATA 한 줄. 숫자는 로케일 영향을 받지 않도록 InvariantCulture로 쓴다 (ICD 3장).</summary>
    public string ToDataLine() => string.Create(CultureInfo.InvariantCulture,
        $"DATA,TEMP={Temp:F1},HUM={Hum},WIND={Wind:F1},ALT={Alt:F1},AZ={Az:F1},STATE={State},DOME={Dome},ILK={Ilk}");
}

/// <summary>
/// 장비 대역 모델 (PROTOCOL.md 11.1 시나리오, 11.2 센서 모델).
/// 상태 전이 규칙은 DeviceStateMachine에만 있고, 모델은 이벤트를 넘기고 결과를 반영한다.
/// ALT는 고정이다. 명령 처리와 SLEW 이동은 아직 연결하지 않았다.
/// </summary>
public sealed class DeviceModel
{
    // ICD 11.1 시나리오
    private const int SamplesBeforeTrigger = 30;
    private const double CcdFaultRise = 2.0;         // °C/s
    private const double CcdFaultMaxBaseline = 12.0; // °C
    private const int DomeCloseSamples = 5;

    // ICD 5.2, 6장 판정 기준
    private const double FaultTemp = 5.0;
    private const double FaultClearTemp = 0.0;
    private const int InterlockHum = 85;
    private const double InterlockWind = 12.0;

    private enum Dome { Open, Closed, Moving }

    private readonly Random _rng;
    private readonly double _ccdDrift;
    private readonly Scenario _scenario;

    // CCD 온도: "기준선 + 노이즈"로 모델링한다. 노이즈를 누적하지 않아야
    // 선형 상승 구간의 창 표준편차가 ICD 9.2에서 가정한 값(약 0.35 °C)이 된다.
    private double _tempBaseline = -20.0;
    private double _hum = 60.0;
    private double _wind = 3.0;
    private double _az = 180.0;

    private int _sampleCount;
    private DeviceState _state;
    private Dome _dome;
    private int _domeMovingLeft; // MOVING으로 더 보낼 DATA 수 (이번 것 포함)
    private bool _interlockLatched;

    public DeviceModel(int seed, double ccdDrift, Scenario scenario = Scenario.Normal)
    {
        _rng = new Random(seed);
        _ccdDrift = ccdDrift;
        _scenario = scenario;

        // ICD 11.1: 장애 시나리오는 관측 중인 상태에서 시작한다.
        (_state, _dome) = scenario == Scenario.Normal
            ? (DeviceState.Idle, Dome.Closed)
            : (DeviceState.Tracking, Dome.Open);
    }

    public Sample Step()
    {
        _sampleCount++;
        var triggered = _sampleCount > SamplesBeforeTrigger;
        var storm = triggered && _scenario == Scenario.Storm;
        var ccdFault = triggered && _scenario == Scenario.CcdFault;

        // 난수는 온도 → 습도 → 풍속 순서로 한 번씩 뽑는다.
        // 순서나 횟수가 바뀌면 같은 --seed로 같은 값을 재현할 수 없다.
        _tempBaseline = ccdFault
            ? Math.Min(_tempBaseline + CcdFaultRise, CcdFaultMaxBaseline)
            : _tempBaseline + _ccdDrift;
        var rawTemp = _tempBaseline + Gaussian(0.1);

        // 평균 회귀 랜덤워크: 평균 쪽으로 조금씩 끌어당기고 노이즈를 더한다.
        _hum += 0.05 * ((storm ? 90.0 : 60.0) - _hum) + Gaussian(0.8);
        _wind += 0.05 * ((storm ? 20.0 : 3.0) - _wind) + Gaussian(0.3);
        _hum = Math.Clamp(_hum, 0, 100);
        _wind = Math.Clamp(_wind, 0, 60);

        // 보내는 값으로 판정한다 (ICD 11.1). 반올림 전 값으로 판정하면
        // WIND=12.0을 보내면서 ILK=0인 줄이 나올 수 있다.
        var temp = Math.Round(rawTemp, 1, MidpointRounding.AwayFromZero);
        var hum = (int)Math.Round(_hum);
        var wind = Math.Round(_wind, 1, MidpointRounding.AwayFromZero);

        if (_dome == Dome.Moving && --_domeMovingLeft == 0)
        {
            _dome = Dome.Closed;
        }

        if (_state == DeviceState.Tracking)
        {
            _az = (_az + 0.004) % 360.0; // 항성 추적 (ICD 11.2)
        }

        if (temp >= FaultTemp)
        {
            Raise(DeviceEvent.FaultDetected, temp, hum, wind);
        }

        if (hum >= InterlockHum || wind >= InterlockWind)
        {
            Raise(DeviceEvent.InterlockTripped, temp, hum, wind);
        }

        return new Sample(
            Temp: temp,
            Hum: hum,
            Wind: wind,
            Alt: 45.0,
            Az: _az,
            State: _state.ToString().ToUpperInvariant(),
            Dome: _dome.ToString().ToUpperInvariant(),
            Ilk: _interlockLatched ? 1 : 0);
    }

    // 한계를 넘어 있는 동안 매 샘플 호출된다. 이미 발동한 이벤트는 Apply가 무시한다 (ICD 5.2, 6장).
    private void Raise(DeviceEvent evt, double temp, int hum, double wind)
    {
        var snapshot = new DeviceSnapshot(
            _state,
            _interlockLatched,
            FaultCleared: temp < FaultClearTemp,
            InterlockCleared: hum < InterlockHum && wind < InterlockWind);

        var outcome = DeviceStateMachine.Apply(snapshot, evt);
        _state = outcome.NextState;

        foreach (var action in outcome.Actions)
        {
            switch (action)
            {
                case DeviceAction.LatchInterlock:
                    _interlockLatched = true; // 해제(RESET)는 명령 처리를 연결할 때 넣는다
                    break;

                case DeviceAction.CloseDome when _dome != Dome.Closed: // 결정 #10
                    _dome = Dome.Moving;
                    _domeMovingLeft = DomeCloseSamples;
                    break;

                    // 나머지는 처리하지 않는다.
                    //   StopMotion: 추적은 STATE=TRACKING일 때만 AZ를 올리므로 NextState만으로 멈춘다.
                    //   Emit*: EVT 송신은 아직 구현하지 않았다.
            }
        }
    }

    /// <summary>Box–Muller 변환으로 만든 N(0, sigma²) 난수.</summary>
    private double Gaussian(double sigma)
    {
        var u1 = 1.0 - _rng.NextDouble(); // (0, 1]
        var u2 = _rng.NextDouble();
        return sigma * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }
}
