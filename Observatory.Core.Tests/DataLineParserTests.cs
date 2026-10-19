using Observatory.Core.Protocol;
using System.Globalization;
using Xunit;

namespace Observatory.Core.Tests;

public class DataLineParserTests
{
    // 시뮬레이터가 실제로 보낸 줄로 교체하세요 (아래는 PROTOCOL.md 예시)
    private const string Golden =
        "DATA,TEMP=-19.8,HUM=62,WIND=3.2,ALT=45.0,AZ=180.0,STATE=TRACKING,DOME=OPEN,ILK=0";

    // 골든 줄을 파싱했을 때 기대하는 모델 (Golden을 바꾸면 이것도 같이 바꿀 것)
    private static readonly TelemetrySample GoldenSample = new TelemetrySample(
        TemperatureC: -19.8,
        HumidityPercent: 62,
        WindSpeedMps: 3.2,
        AltitudeDeg: 45.0,
        AzimuthDeg: 180.0,
        State: DeviceState.TRACKING,
        Dome: DomeState.OPEN,
        InterlockLatched: false);

    // ------------------------------------------------------------
    // 헬퍼
    // ------------------------------------------------------------

    /// <summary>골든 줄의 find 부분을 replace로 바꾼다. find가 없으면 오타이므로 즉시 실패시킨다.</summary>
    private static string With(string find, string replace)
    {
        Assert.Contains(find, Golden);
        return Golden.Replace(find, replace);
    }

    /// <summary>성공해야 하는 줄을 파싱해서 모델을 돌려준다.</summary>
    private static TelemetrySample ParseOk(string line)
    {
        var ok = DataLineParser.TryParse(line, out var sample, out var error);
        Assert.True(ok, $"파싱 실패: {error} / 입력: {line}");
        Assert.Null(error);
        Assert.NotNull(sample);
        return sample!;
    }

    /// <summary>실패해야 하는 줄을 검증한다. keyword가 있으면 에러 메시지에 포함돼야 한다(엉뚱한 이유로 실패하는 것 방지).</summary>
    private static void AssertFails(string? line, string? keyword = null)
    {
        var ok = DataLineParser.TryParse(line, out var sample, out var error);
        Assert.False(ok, $"실패해야 하는데 성공함: {line}");
        Assert.Null(sample);
        Assert.False(string.IsNullOrEmpty(error));
        if (keyword is not null)
        {
            Assert.Contains(keyword, error!);
        }
    }

    // ------------------------------------------------------------
    // 1. 골든 / 정상 변형
    // ------------------------------------------------------------

    [Fact]
    public void 골든_줄은_기대한_모델로_파싱된다()
    {
        Assert.Equal(GoldenSample, ParseOk(Golden));
    }

    [Fact]
    public void 키_순서가_달라도_같은_모델이_나온다()
    {
        const string shuffled =
            "DATA,ILK=0,DOME=OPEN,STATE=TRACKING,AZ=180.0,ALT=45.0,WIND=3.2,HUM=62,TEMP=-19.8";
        Assert.Equal(GoldenSample, ParseOk(shuffled));
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    [InlineData("\r")]
    [InlineData("\r\n\r\n")]
    public void 줄_끝_문자는_무시된다(string suffix)
    {
        Assert.Equal(GoldenSample, ParseOk(Golden + suffix));
    }

    [Theory]
    [InlineData("ILK=0", "ILK=0,FOO=1")]            // 끝에 모르는 키
    [InlineData("HUM=62,", "HUM=62,FOO=abc,")]      // 중간에 모르는 키
    public void 모르는_키는_무시한다(string find, string replace)
    {
        Assert.Equal(GoldenSample, ParseOk(With(find, replace)));
    }

    // ------------------------------------------------------------
    // 2. 범위 경계 (성공): 값까지 확인해서 Replace 오타로 우연히 통과하는 것을 막는다
    // ------------------------------------------------------------

    [Theory]
    [InlineData("-60", -60.0)]
    [InlineData("40", 40.0)]
    [InlineData("0", 0.0)]
    public void TEMP_범위_안은_성공한다(string raw, double expected)
    {
        var sample = ParseOk(With("TEMP=-19.8", $"TEMP={raw}"));
        Assert.Equal(expected, sample.TemperatureC);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("100", 100)]
    public void HUM_범위_안은_성공한다(string raw, int expected)
    {
        var sample = ParseOk(With("HUM=62", $"HUM={raw}"));
        Assert.Equal(expected, sample.HumidityPercent);
    }

    [Theory]
    [InlineData("0", 0.0)]
    [InlineData("60", 60.0)]
    public void WIND_범위_안은_성공한다(string raw, double expected)
    {
        var sample = ParseOk(With("WIND=3.2", $"WIND={raw}"));
        Assert.Equal(expected, sample.WindSpeedMps);
    }

    [Theory]
    [InlineData("0", 0.0)]
    [InlineData("90", 90.0)]
    public void ALT_범위_안은_성공한다(string raw, double expected)
    {
        var sample = ParseOk(With("ALT=45.0", $"ALT={raw}"));
        Assert.Equal(expected, sample.AltitudeDeg);
    }

    [Theory]
    [InlineData("0", 0.0)]
    [InlineData("359.9", 359.9)]
    public void AZ_범위_안은_성공한다(string raw, double expected)
    {
        var sample = ParseOk(With("AZ=180.0", $"AZ={raw}"));
        Assert.Equal(expected, sample.AzimuthDeg);
    }

    // ------------------------------------------------------------
    // 3. enum / ILK 정상값
    // ------------------------------------------------------------

    public static IEnumerable<object[]> DeviceStateNames =>
        Enum.GetNames<DeviceState>().Select(n => new object[] { n });

    public static IEnumerable<object[]> DomeStateNames =>
        Enum.GetNames<DomeState>().Select(n => new object[] { n });

    [Theory]
    [MemberData(nameof(DeviceStateNames))]
    public void STATE_정의된_모든_멤버가_파싱된다(string name)
    {
        var sample = ParseOk(With("STATE=TRACKING", $"STATE={name}"));
        Assert.Equal(Enum.Parse<DeviceState>(name), sample.State);
    }

    [Theory]
    [MemberData(nameof(DomeStateNames))]
    public void DOME_정의된_모든_멤버가_파싱된다(string name)
    {
        var sample = ParseOk(With("DOME=OPEN", $"DOME={name}"));
        Assert.Equal(Enum.Parse<DomeState>(name), sample.Dome);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", true)]
    public void ILK_0과_1이_파싱된다(string raw, bool expected)
    {
        var sample = ParseOk(With("ILK=0", $"ILK={raw}"));
        Assert.Equal(expected, sample.InterlockLatched);
    }

    // ------------------------------------------------------------
    // 4. 공백 허용 (결정: 토큰·키·값 앞뒤 공백은 무시)
    //    ※ 파서에 Trim 변경을 적용하기 전에는 STATE/DOME/ILK 케이스가 빨강으로 뜬다
    // ------------------------------------------------------------

    [Theory]
    [InlineData("TEMP=-19.8", " TEMP = -19.8 ")]
    [InlineData("HUM=62", "HUM= 62")]
    [InlineData("WIND=3.2", "WIND=3.2 ")]
    [InlineData("STATE=TRACKING", "STATE= TRACKING ")]
    [InlineData("DOME=OPEN", "DOME =OPEN")]
    [InlineData("ILK=0", "ILK= 0 ")]
    [InlineData("DATA,", "DATA ,")]
    public void 토큰_앞뒤_공백은_허용된다(string find, string replace)
    {
        Assert.Equal(GoldenSample, ParseOk(With(find, replace)));
    }

    // ------------------------------------------------------------
    // 5. 실패: 비어 있는 입력
    // ------------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n")]
    public void 빈_입력은_실패한다(string? line)
    {
        AssertFails(line);
    }

    // ------------------------------------------------------------
    // 6. 실패: 줄 전체가 깨진 경우
    // ------------------------------------------------------------

    [Theory]
    [InlineData("DATA")]
    [InlineData("DATA,")]
    [InlineData("DATA,,")]
    [InlineData(",,,")]
    [InlineData("garbage")]
    [InlineData("ACK,OK")]
    public void 줄_전체가_깨지면_실패한다(string line)
    {
        AssertFails(line);
    }

    // ------------------------------------------------------------
    // 7. 실패: 접두어 / 토큰 형식
    // ------------------------------------------------------------

    [Theory]
    [InlineData("DATA,", "ACK,", "format")]                  // 다른 접두어
    [InlineData("DATA,", "data,", "format")]                 // 대소문자
    [InlineData("DATA,", "", "format")]                      // 접두어 없음
    [InlineData("DATA,", "DATA,DATA,", "format")]            // 접두어 중복
    [InlineData("TEMP=-19.8", "TEMP", "TEMP")]               // '=' 없음
    [InlineData("TEMP=-19.8", "=5", "=5")]                   // 키 없음
    [InlineData("TEMP=-19.8", " =5", "format")]              // 공백뿐인 키
    [InlineData("ILK=0", "ILK=0,", "format")]                // 끝 쉼표 (빈 토큰)
    [InlineData("TEMP=-19.8", "TEMP=-19,8", "format")]       // 소수점에 쉼표 (토큰이 쪼개짐)
    public void 접두어나_토큰_형식이_틀리면_실패한다(string find, string replace, string keyword)
    {
        AssertFails(With(find, replace), keyword);
    }

    // ------------------------------------------------------------
    // 8. 실패: 필수 키 누락 (키 하나씩 제거)
    // ------------------------------------------------------------

    [Theory]
    [InlineData("TEMP=-19.8,", "TEMP")]
    [InlineData("HUM=62,", "HUM")]
    [InlineData("WIND=3.2,", "WIND")]
    [InlineData("ALT=45.0,", "ALT")]
    [InlineData("AZ=180.0,", "AZ")]
    [InlineData("STATE=TRACKING,", "STATE")]
    [InlineData("DOME=OPEN,", "DOME")]
    [InlineData(",ILK=0", "ILK")]
    public void 필수_키가_없으면_실패한다(string removed, string key)
    {
        AssertFails(With(removed, ""), key);
    }

    // ------------------------------------------------------------
    // 9. 실패: 중복 키
    // ------------------------------------------------------------

    [Theory]
    [InlineData("ILK=0", "ILK=0,TEMP=1", "TEMP")]    // 값이 다른 중복
    [InlineData("ILK=0", "ILK=0,HUM=62", "HUM")]     // 값이 같은 중복
    [InlineData("ILK=0", "ILK=0,FOO=1,FOO=2", "FOO")] // 모르는 키도 중복이면 실패
    public void 같은_키가_두_번_오면_실패한다(string find, string replace, string key)
    {
        AssertFails(With(find, replace), key);
    }

    // ------------------------------------------------------------
    // 10. 실패: 범위 밖
    // ------------------------------------------------------------

    [Theory]
    [InlineData("TEMP=-19.8", "TEMP=-60.1", "TEMP")]
    [InlineData("TEMP=-19.8", "TEMP=40.1", "TEMP")]
    [InlineData("HUM=62", "HUM=-1", "HUM")]
    [InlineData("HUM=62", "HUM=101", "HUM")]
    [InlineData("WIND=3.2", "WIND=-0.1", "WIND")]
    [InlineData("WIND=3.2", "WIND=60.1", "WIND")]
    [InlineData("ALT=45.0", "ALT=-0.1", "ALT")]
    [InlineData("ALT=45.0", "ALT=90.1", "ALT")]
    [InlineData("AZ=180.0", "AZ=-0.1", "AZ")]
    [InlineData("AZ=180.0", "AZ=360", "AZ")]         // 상한 미포함
    [InlineData("AZ=180.0", "AZ=360.0", "AZ")]
    public void 범위_밖이면_실패한다(string find, string replace, string key)
    {
        AssertFails(With(find, replace), key);
    }

    // ------------------------------------------------------------
    // 11. 실패: 숫자 변환 불가 / NaN / Infinity
    // ------------------------------------------------------------

    [Theory]
    [InlineData("TEMP=-19.8", "TEMP=abc", "TEMP")]
    [InlineData("TEMP=-19.8", "TEMP=", "TEMP")]                // 빈 값
    [InlineData("TEMP=-19.8", "TEMP= ", "TEMP")]               // 공백뿐인 값
    [InlineData("TEMP=-19.8", "TEMP=-19 .8", "TEMP")]          // 값 중간 공백
    [InlineData("TEMP=-19.8", "TEMP=-19.8=1", "TEMP")]         // 값에 '=' 포함
    [InlineData("TEMP=-19.8", "TEMP=NaN", "TEMP")]
    [InlineData("TEMP=-19.8", "TEMP=-Infinity", "TEMP")]
    [InlineData("TEMP=-19.8", "TEMP=1e999", "TEMP")]           // 파싱 시 Infinity가 되는 값
    [InlineData("WIND=3.2", "WIND=abc", "WIND")]
    [InlineData("WIND=3.2", "WIND=Infinity", "WIND")]
    [InlineData("ALT=45.0", "ALT=abc", "ALT")]
    [InlineData("AZ=180.0", "AZ=abc", "AZ")]
    [InlineData("HUM=62", "HUM=abc", "HUM")]
    [InlineData("HUM=62", "HUM=62.5", "HUM")]                  // int 자리에 소수
    [InlineData("HUM=62", "HUM=99999999999", "HUM")]           // int 오버플로
    public void 숫자로_변환할_수_없으면_실패한다(string find, string replace, string key)
    {
        AssertFails(With(find, replace), key);
    }

    // ------------------------------------------------------------
    // 12. 실패: enum / ILK
    // ------------------------------------------------------------

    [Theory]
    [InlineData("STATE=TRACKING", "STATE=FOO", "STATE")]
    [InlineData("STATE=TRACKING", "STATE=1", "STATE")]         // 숫자 문자열은 거부
    [InlineData("STATE=TRACKING", "STATE=7", "STATE")]
    [InlineData("STATE=TRACKING", "STATE=tracking", "STATE")]  // 대소문자 구분
    [InlineData("STATE=TRACKING", "STATE=", "STATE")]
    [InlineData("STATE=TRACKING", "STATE=TRACK ING", "STATE")] // 값 중간 공백
    [InlineData("DOME=OPEN", "DOME=7", "DOME")]
    [InlineData("DOME=OPEN", "DOME=open", "DOME")]
    [InlineData("DOME=OPEN", "DOME=0", "DOME")]
    [InlineData("DOME=OPEN", "DOME=", "DOME")]
    [InlineData("ILK=0", "ILK=2", "ILK")]
    [InlineData("ILK=0", "ILK=true", "ILK")]
    [InlineData("ILK=0", "ILK=00", "ILK")]
    [InlineData("ILK=0", "ILK=-1", "ILK")]
    [InlineData("ILK=0", "ILK=", "ILK")]
    public void enum이나_ILK가_정의에_없으면_실패한다(string find, string replace, string key)
    {
        AssertFails(With(find, replace), key);
    }

    // ------------------------------------------------------------
    // 13. 임의 입력에도 예외가 없고, 결과 규칙(성공/실패 계약)을 지킨다
    // ------------------------------------------------------------

    [Fact]
    public void 임의_입력에도_예외가_없고_출력_규칙을_지킨다()
    {
        var rng = new Random(42); // 시드 고정 → 실패 시 재현 가능
        const string alphabet = "DATA,=TEMPHUMWINDALTAZSTEOKILK0123456789.-+eE NaIf\r\n";

        for (int i = 0; i < 3000; i++)
        {
            string line = (i % 3) switch
            {
                // 완전 임의 문자열
                0 => new string(Enumerable.Range(0, rng.Next(0, 80))
                        .Select(_ => alphabet[rng.Next(alphabet.Length)]).ToArray()),
                // 골든 줄의 한 글자를 임의 문자로 교체
                1 => ReplaceOneChar(Golden, rng, alphabet),
                // 골든 줄의 한 글자를 삭제
                _ => Golden.Remove(rng.Next(Golden.Length), 1),
            };

            var ok = DataLineParser.TryParse(line, out var sample, out var error);

            if (ok)
            {
                Assert.NotNull(sample);
                Assert.Null(error);
            }
            else
            {
                Assert.Null(sample);
                Assert.False(string.IsNullOrEmpty(error), $"에러 메시지가 비어 있음: {line}");
            }
        }
    }

    private static string ReplaceOneChar(string source, Random rng, string alphabet)
    {
        var chars = source.ToCharArray();
        chars[rng.Next(chars.Length)] = alphabet[rng.Next(alphabet.Length)];
        return new string(chars);
    }

    ///
    // 로케일 예외 테스트
    /// 
    [Fact]
    public void 소수점이_쉼표인_로케일에서도_파싱된다()
    {    
        var original = CultureInfo.CurrentCulture;
        try    
        {        
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");   // 소수점이 ','인 로케일        
            Assert.Equal(GoldenSample, ParseOk(Golden));    
        }    
        finally    
        {        
            CultureInfo.CurrentCulture = original;                   // 반드시 원복
        }
    }
}