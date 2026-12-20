using Observatory.Core.Commands;
using Observatory.Core.Protocol;
using System.Globalization;

namespace Observatory.Core.Tests.Protocol;

// 근거 표기: "ICD x.y" = PROTOCOL.md v0.2.4 절 번호, "결정 #n" = docs/m2-icd-notes.md 3장 번호
public class CommandLineTests
{
    // ICD 7.2 예시 그대로: C→S  CMD,SLEW,ID=17,ALT=60,AZ=200
    [Fact]
    public void SLEW_정수_좌표는_ICD_예시와_같은_줄이_된다()
    {
        var line = CommandLine.Build(DeviceCommand.Slew(60, 200), 17);

        Assert.Equal("CMD,SLEW,ID=17,ALT=60,AZ=200", line);
    }

    // ICD 7.1: 인자가 없는 명령은 이름과 ID만 보낸다. 이름은 줄 표기(대문자, 밑줄) 그대로
    public static TheoryData<string, string> NoArgCommands => new()
    {
        { "TRACK", "CMD,TRACK,ID=3" },
        { "ABORT", "CMD,ABORT,ID=3" },
        { "OPEN_DOME", "CMD,OPEN_DOME,ID=3" },
        { "CLOSE_DOME", "CMD,CLOSE_DOME,ID=3" },
        { "RESET", "CMD,RESET,ID=3" },
    };

    [Theory]
    [MemberData(nameof(NoArgCommands))]
    public void 인자_없는_명령은_이름과_ID만_보낸다(string name, string expected)
    {
        var command = name switch
        {
            "TRACK" => DeviceCommand.Track(),
            "ABORT" => DeviceCommand.Abort(),
            "OPEN_DOME" => DeviceCommand.OpenDome(),
            "CLOSE_DOME" => DeviceCommand.CloseDome(),
            "RESET" => DeviceCommand.Reset(),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        Assert.Equal(expected, CommandLine.Build(command, 3));
    }

    // 결정 #22·#23: InvariantCulture 고정 소수점, 소수 둘째 자리까지 (셋째 자리에서 반올림, 중간값은 0에서 먼 쪽)
    [Theory]
    [InlineData(60.125, "60.13")]
    [InlineData(2.675, "2.68")]
    [InlineData(359.994, "359.99")]
    [InlineData(359.996, "360")]   // 서버가 OUT_OF_RANGE로 거부 (ICD 7.1, 0 ≤ AZ < 360). 줄 생성은 범위를 검사하지 않는다
    [InlineData(-0.001, "-0")]     // 서버가 0으로 받는다 (결정 #12)
    [InlineData(0.00001, "0")]     // 기본 서식이면 1E-05 → 서버 INVALID_ARG (결정 #12)
    [InlineData(45.5, "45.5")]
    public void SLEW_좌표는_소수_둘째_자리까지_고정_소수점으로_쓴다(double value, string expected)
    {
        var line = CommandLine.Build(DeviceCommand.Slew(value, value), 1);

        Assert.Equal($"CMD,SLEW,ID=1,ALT={expected},AZ={expected}", line);
    }

    // ICD 3장: 숫자는 '.' 소수점 (로케일 영향 금지)
    [Fact]
    public void 현재_문화권이_쉼표_소수점이어도_점으로_쓴다()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            Assert.Equal("CMD,SLEW,ID=1,ALT=45.5,AZ=180.25", CommandLine.Build(DeviceCommand.Slew(45.5, 180.25), 1));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    // 결정 #22: NaN·Infinity는 줄을 만들 때 거부한다
    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.NaN)]
    [InlineData(double.PositiveInfinity, 0)]
    [InlineData(0, double.NegativeInfinity)]
    public void SLEW_좌표가_유한수가_아니면_줄을_만들지_않는다(double alt, double az)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CommandLine.Build(DeviceCommand.Slew(alt, az), 1));
    }

    // ICD 7.2: ID는 1부터 증가하는 정수
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ID가_1보다_작으면_줄을_만들지_않는다(int id)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CommandLine.Build(DeviceCommand.Track(), id));
    }
}
