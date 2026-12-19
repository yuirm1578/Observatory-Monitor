namespace Observatory.Core.Tests.Commands;

/// <summary>
/// 클라이언트의 CMD 전송 → ACK 매칭 → Timeout·Retry 테스트 자리 (M2 2단계).
/// 지금은 이름만 잡아 두었다. 구현할 때 Skip을 지우고, 먼저 실패(Red)하는 것을 확인한 뒤 프로덕션 코드를 쓴다.
/// 기준: PROTOCOL.md 7.2(ID와 ACK 형식), 7.3(Timeout 2000 ms, 최대 3회 시도, 재시도 시 같은 ID), 7.4(in-flight 최대 1개)
/// </summary>
public class CommandAckMatchingTests
{
    private const string Pending = "M2 2단계에서 구현";

    // ICD 7.4: 응답 대기 중에는 새 명령을 보내지 않는다 (in-flight 최대 1개)
    [Fact(Skip = Pending)]
    public void InFlight_명령이_1개일_때_새_명령은_거부된다()
    {
    }

    // ICD 7.2: ACK는 CMD의 ID를 되돌려준다. 예) CMD,SLEW,ID=17,... → ACK,SLEW,OK,ID=17
    [Fact(Skip = Pending)]
    public void ACK가_보낸_명령과_ID로_매칭된다()
    {
    }

    // ICD 7.2 "ID를 둔 이유": 늦게 온 이전 시도의 ACK, 모르는 ID의 ACK는 현재 명령에 붙이지 않는다
    [Fact(Skip = Pending)]
    public void 매칭되지_않는_ACK는_무시하고_로그에_남긴다()
    {
    }

    // ICD 7.3: 응답 Timeout 기본값 2000 ms
    [Fact(Skip = Pending)]
    public void 응답이_없으면_Timeout이_발생한다()
    {
    }

    // ICD 7.3: 최대 시도 3회(최초 1회 + 재시도 2회), 재시도 때 같은 ID를 다시 쓴다
    [Fact(Skip = Pending)]
    public void Timeout_후_최대_시도_횟수만큼_같은_ID로_재전송한다()
    {
    }
}
