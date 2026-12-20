using Observatory.Core.Commands;
using Observatory.Core.Protocol;

namespace Observatory.Core.Tests.Protocol;

// 근거 표기: "ICD x.y" = PROTOCOL.md v0.2.4 절 번호
public class AckLineParserTests
{
    private static AckLine ParseOk(string line)
    {
        var ok = AckLineParser.TryParse(line, out var ack, out var error);
        Assert.True(ok, $"파싱 실패: {error} / 입력: {line}");
        Assert.Null(error);
        Assert.NotNull(ack);
        return ack;
    }

    private static void AssertFails(string? line)
    {
        var ok = AckLineParser.TryParse(line, out var ack, out var error);
        Assert.False(ok, $"실패해야 하는데 성공함: {line}");
        Assert.Null(ack);
        Assert.False(string.IsNullOrEmpty(error));
    }

    // ------------------------------------------------------------
    // 1. 골든 샘플 (PROTOCOL.md 7.2에서 그대로 복사)
    // ------------------------------------------------------------

    [Fact]
    public void OK_ACK_골든_샘플을_읽는다()
    {
        var ack = ParseOk("ACK,SLEW,OK,ID=17");

        Assert.Equal(new AckLine(CommandName.Slew, AckResult.Ok, 17, null), ack);
    }

    [Fact]
    public void ERR_ACK_골든_샘플을_읽는다()
    {
        var ack = ParseOk("ACK,SLEW,ERR,ID=17,CODE=BUSY");

        Assert.Equal(new AckLine(CommandName.Slew, AckResult.Err, 17, AckErrorCode.Busy), ack);
    }

    // ICD 7.2 CODE 표 7종
    [Theory]
    [InlineData("BUSY", AckErrorCode.Busy)]
    [InlineData("INVALID_ARG", AckErrorCode.InvalidArg)]
    [InlineData("OUT_OF_RANGE", AckErrorCode.OutOfRange)]
    [InlineData("INTERLOCK", AckErrorCode.Interlock)]
    [InlineData("FAULT", AckErrorCode.Fault)]
    [InlineData("UNKNOWN_CMD", AckErrorCode.UnknownCmd)]
    [InlineData("NOT_CLEARED", AckErrorCode.NotCleared)]
    public void ERR_CODE_7종을_모두_읽는다(string wire, AckErrorCode expected)
    {
        var ack = ParseOk($"ACK,SLEW,ERR,ID=5,CODE={wire}");

        Assert.Equal(expected, ack.Code);
    }

    // ICD 6장 (v0.2.4 정정): ACK,RESET,ERR,ID=n,CODE=NOT_CLEARED / ACK,<명령>,ERR,ID=n,CODE=INTERLOCK
    [Theory]
    [InlineData("ACK,RESET,ERR,ID=9,CODE=NOT_CLEARED", CommandName.Reset, AckErrorCode.NotCleared)]
    [InlineData("ACK,OPEN_DOME,ERR,ID=9,CODE=INTERLOCK", CommandName.OpenDome, AckErrorCode.Interlock)]
    [InlineData("ACK,CLOSE_DOME,ERR,ID=9,CODE=FAULT", CommandName.CloseDome, AckErrorCode.Fault)]
    public void 밑줄이_있는_명령_이름도_읽는다(string line, CommandName name, AckErrorCode code)
    {
        var ack = ParseOk(line);

        Assert.Equal(new AckLine(name, AckResult.Err, 9, code), ack);
    }

    // ------------------------------------------------------------
    // 2. 형식 허용 (ICD 2장·3장)
    // ------------------------------------------------------------

    // ICD 3장: KEY=VALUE는 순서에 의존하지 않는다
    [Fact]
    public void 키_순서가_바뀌어도_읽는다()
    {
        var ack = ParseOk("ACK,SLEW,ERR,CODE=BUSY,ID=17");

        Assert.Equal(new AckLine(CommandName.Slew, AckResult.Err, 17, AckErrorCode.Busy), ack);
    }

    // ICD 3장: 모르는 키는 무시한다 (하위 호환)
    [Fact]
    public void 모르는_키는_무시한다()
    {
        var ack = ParseOk("ACK,TRACK,OK,ID=4,EXTRA=1");

        Assert.Equal(new AckLine(CommandName.Track, AckResult.Ok, 4, null), ack);
    }

    // ICD 2장: 수신 측은 \r이 붙어 있으면 제거
    [Fact]
    public void 끝에_붙은_CR은_제거한다()
    {
        var ack = ParseOk("ACK,ABORT,OK,ID=2\r");

        Assert.Equal(new AckLine(CommandName.Abort, AckResult.Ok, 2, null), ack);
    }

    // ------------------------------------------------------------
    // 3. 거부 (ICD 3장: 형식 위반 줄은 무시하고 로그)
    // ------------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ACK,SLEW,OK")]                       // ID 없음
    [InlineData("ACK,SLEW,OK,ID=0")]                  // ID는 1부터
    [InlineData("ACK,SLEW,OK,ID=-3")]
    [InlineData("ACK,SLEW,OK,ID=abc")]
    [InlineData("ACK,SLEW,OK,ID=1.5")]
    [InlineData("ACK,SLEW,OK,ID=17,ID=18")]           // 같은 키 두 번
    [InlineData("ACK,SLEW,DONE,ID=17")]               // RESULT는 OK|ERR
    [InlineData("ACK,SLEW,ERR,ID=17")]                // ERR인데 CODE 없음
    [InlineData("ACK,SLEW,ERR,ID=17,CODE=NOPE")]      // 7.2 표에 없는 CODE
    [InlineData("ACK,FOCUS,OK,ID=17")]                // 7.1에 없는 명령
    [InlineData("ack,slew,ok,id=17")]                 // 대소문자 구분 (3장)
    [InlineData("ACK,SLEW,OK,ID17")]                  // '=' 없음
    [InlineData("DATA,TEMP=-19.8,HUM=62,WIND=3.2,ALT=45.0,AZ=180.0,STATE=TRACKING,DOME=OPEN,ILK=0")]
    [InlineData("EVT,SLEW,DONE,ALT=60.0,AZ=200.0")]
    public void 형식이_틀린_줄은_거부한다(string? line)
    {
        AssertFails(line);
    }
}
