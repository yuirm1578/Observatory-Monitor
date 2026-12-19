using Telescope.Simulator;

namespace Telescope.Simulator.Tests;

// 근거 표기: "ICD x.y" = PROTOCOL.md v0.2.3 절 번호
public sealed class ScenarioTests
{
    private const double Drift = 0.02;

    private static List<Sample> Run(Scenario scenario, int seed, int count, double drift = Drift)
    {
        var model = new DeviceModel(seed, drift, scenario);
        return Enumerable.Range(0, count).Select(_ => model.Step()).ToList();
    }

    // ───────── 옵션 (ICD 11.1) ─────────

    [Theory]
    [InlineData("normal", Scenario.Normal)]
    [InlineData("storm", Scenario.Storm)]
    [InlineData("ccd-fault", Scenario.CcdFault)]
    public void Options_parses_scenario(string value, Scenario expected)
    {
        Assert.Equal(expected, Options.Parse(["--scenario", value]).Scenario);
    }

    [Fact]
    public void Options_defaults_to_normal()
    {
        Assert.Equal(Scenario.Normal, Options.Parse([]).Scenario);
    }

    [Theory]
    [InlineData("typhoon")]
    [InlineData("Storm")] // 프로토콜과 같이 대소문자를 구분한다
    [InlineData("1")]     // Enum.Parse를 쓰면 숫자가 통과하므로 막는다
    public void Options_rejects_unknown_scenario(string value)
    {
        Assert.Throws<ArgumentException>(() => Options.Parse(["--scenario", value]));
    }

    // ───────── normal: 기존 동작 보존 ─────────

    // 시나리오를 넣기 전 코드(커밋 2aef306)가 seed=42로 보낸 값이다.
    // 난수를 뽑는 순서나 횟수가 바뀌면 실패한다.
    [Theory]
    [InlineData(1, "DATA,TEMP=-19.9,HUM=60,WIND=3.0,ALT=45.0,AZ=180.0,STATE=IDLE,DOME=CLOSED,ILK=0")]
    [InlineData(2, "DATA,TEMP=-20.1,HUM=60,WIND=3.0,ALT=45.0,AZ=180.0,STATE=IDLE,DOME=CLOSED,ILK=0")]
    [InlineData(3, "DATA,TEMP=-20.0,HUM=60,WIND=3.3,ALT=45.0,AZ=180.0,STATE=IDLE,DOME=CLOSED,ILK=0")]
    [InlineData(31, "DATA,TEMP=-19.5,HUM=62,WIND=4.3,ALT=45.0,AZ=180.0,STATE=IDLE,DOME=CLOSED,ILK=0")]
    [InlineData(60, "DATA,TEMP=-18.7,HUM=57,WIND=3.7,ALT=45.0,AZ=180.0,STATE=IDLE,DOME=CLOSED,ILK=0")]
    [InlineData(600, "DATA,TEMP=-8.0,HUM=60,WIND=1.7,ALT=45.0,AZ=180.0,STATE=IDLE,DOME=CLOSED,ILK=0")]
    public void Normal_keeps_the_original_output(int tick, string expected)
    {
        Assert.Equal(expected, Run(Scenario.Normal, 42, tick)[tick - 1].ToDataLine());
    }

    // ───────── 장애 시나리오 공통 (ICD 11.1) ─────────

    [Theory]
    [InlineData(Scenario.Storm)]
    [InlineData(Scenario.CcdFault)]
    public void Fault_scenarios_start_tracking_with_open_dome(Scenario scenario)
    {
        foreach (var s in Enumerable.Range(1, 50).SelectMany(seed => Run(scenario, seed, 30)))
        {
            Assert.Equal("TRACKING", s.State);
            Assert.Equal("OPEN", s.Dome);
            Assert.Equal(0, s.Ilk);
        }
    }

    // 30번째 DATA까지는 정상과 값이 같고, 31번째부터 달라진다
    [Fact]
    public void Scenario_starts_at_the_31st_sample()
    {
        var normal = Run(Scenario.Normal, 42, 31);
        var storm = Run(Scenario.Storm, 42, 31);
        var ccdFault = Run(Scenario.CcdFault, 42, 31);

        for (var i = 0; i < 30; i++)
        {
            Assert.Equal((normal[i].Temp, normal[i].Hum, normal[i].Wind), (storm[i].Temp, storm[i].Hum, storm[i].Wind));
            Assert.Equal((normal[i].Temp, normal[i].Hum, normal[i].Wind), (ccdFault[i].Temp, ccdFault[i].Hum, ccdFault[i].Wind));
        }

        Assert.True(storm[30].Wind > normal[30].Wind);
        Assert.True(ccdFault[30].Temp > normal[30].Temp + 1.5);
    }

    [Theory]
    [InlineData(Scenario.Normal)]
    [InlineData(Scenario.Storm)]
    [InlineData(Scenario.CcdFault)]
    public void Same_seed_gives_the_same_lines(Scenario scenario)
    {
        Assert.Equal(
            Run(scenario, 7, 120).Select(s => s.ToDataLine()).ToList(),
            Run(scenario, 7, 120).Select(s => s.ToDataLine()).ToList());
    }

    // 범위를 벗어나면 클라이언트 파서가 줄을 버려서 화면이 멈춘 것처럼 보인다 (ICD 4장)
    [Theory]
    [InlineData(Scenario.Storm)]
    [InlineData(Scenario.CcdFault)]
    public void Values_stay_inside_the_DATA_range(Scenario scenario)
    {
        foreach (var s in Enumerable.Range(1, 20).SelectMany(seed => Run(scenario, seed, 600)))
        {
            Assert.True(s.Temp is >= -60 and <= 40, $"TEMP={s.Temp}");
            Assert.True(s.Hum is >= 0 and <= 100, $"HUM={s.Hum}");
            Assert.True(s.Wind is >= 0 and <= 60, $"WIND={s.Wind}");
            Assert.True(s.Az is >= 0 and < 360, $"AZ={s.Az}");
        }
    }

    // ───────── storm (ICD 6장) ─────────

    [Fact]
    public void Storm_latches_interlock_on_the_first_sample_over_the_limit()
    {
        for (var seed = 1; seed <= 50; seed++)
        {
            var samples = Run(Scenario.Storm, seed, 90);
            var over = samples.FindIndex(s => s.Hum >= 85 || s.Wind >= 12.0);
            var latched = samples.FindIndex(s => s.Ilk == 1);

            Assert.True(over >= 30, $"seed={seed}: 60초 안에 한계를 넘어야 한다");
            Assert.Equal(over, latched);
            Assert.Equal("IDLE", samples[latched].State);
            Assert.Equal("MOVING", samples[latched].Dome);
        }
    }

    [Fact]
    public void Storm_closes_the_dome_in_5_seconds_and_keeps_it_closed()
    {
        var samples = Run(Scenario.Storm, 42, 200);
        var latched = samples.FindIndex(s => s.Ilk == 1);

        Assert.All(samples.Skip(latched).Take(5), s => Assert.Equal("MOVING", s.Dome));
        Assert.All(samples.Skip(latched + 5), s => Assert.Equal("CLOSED", s.Dome));
    }

    // RESET이 없으면 인터록과 IDLE이 그대로 유지된다 (ICD 6장)
    [Fact]
    public void Interlock_stays_latched_while_the_storm_continues()
    {
        var samples = Run(Scenario.Storm, 42, 600);
        var latched = samples.FindIndex(s => s.Ilk == 1);

        Assert.All(samples.Skip(latched), s =>
        {
            Assert.Equal(1, s.Ilk);
            Assert.Equal("IDLE", s.State);
        });
    }

    // ───────── ccd-fault (ICD 5.2) ─────────

    [Fact]
    public void Ccd_fault_enters_FAULT_on_the_first_sample_at_5_degrees()
    {
        for (var seed = 1; seed <= 50; seed++)
        {
            var samples = Run(Scenario.CcdFault, seed, 60);
            var over = samples.FindIndex(s => s.Temp >= 5.0);
            var fault = samples.FindIndex(s => s.State == "FAULT");

            Assert.True(over >= 30, $"seed={seed}: 30초 안에 5.0도를 넘어야 한다");
            Assert.Equal(over, fault);
        }
    }

    // FAULT는 시나리오와 관계없이 '임의 상태'에서 걸린다 (ICD 5.2). 정확히 5.0도인 경우도 포함한다.
    [Fact]
    public void Slow_drift_in_normal_also_enters_FAULT_at_5_degrees()
    {
        var exactly = 0;
        for (var seed = 1; seed <= 100; seed++)
        {
            var samples = Run(Scenario.Normal, seed, 150, drift: 0.25);
            var over = samples.FindIndex(s => s.Temp >= 5.0);

            Assert.Equal("IDLE", samples[over - 1].State);
            Assert.Equal("FAULT", samples[over].State);
            if (samples[over].Temp == 5.0)
            {
                exactly++;
            }
        }

        Assert.True(exactly > 0, "경계값 5.0이 한 번은 나와야 '이상'과 '초과'를 구분할 수 있다");
    }

    // 장비 이상은 인터록이 아니다. 돔을 닫거나 ILK를 걸지 않는다 (ICD 5.2)
    [Fact]
    public void Ccd_fault_stays_in_FAULT_and_leaves_dome_and_interlock_alone()
    {
        var samples = Run(Scenario.CcdFault, 42, 300);
        var fault = samples.FindIndex(s => s.State == "FAULT");

        Assert.All(samples.Skip(fault), s =>
        {
            Assert.Equal("FAULT", s.State);
            Assert.Equal("OPEN", s.Dome);
            Assert.Equal(0, s.Ilk);
            Assert.True(s.Temp > 0.0, "온도가 높게 유지돼야 리셋 불가 상황을 시연할 수 있다");
        });
    }
}
