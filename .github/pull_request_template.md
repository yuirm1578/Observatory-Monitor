> **규칙: 아래 "이 PR이 하는 일"을 한 문장으로 쓰지 못하면 PR을 쪼갠다.**
> 기능 변경과 포맷·리팩터링은 같은 PR(같은 커밋)에 섞지 않는다.

## 이 PR이 하는 일 (한 문장)

<!-- 예: 클라이언트가 보낸 CMD와 받은 ACK를 ID로 짝지어 in-flight 명령을 1개로 제한한다. -->

## 변경 이유

<!-- 왜 지금 필요한가. 관련 마일스톤(M2~M6), ICD 절, docs/m2-icd-notes.md의 결정 번호가 있으면 적는다. -->

## 테스트

<!-- 추가하거나 바꾼 테스트. 먼저 실패(Red)하는 것을 확인했는지 적는다. -->

- 추가:
- 변경:
- Red 확인: [ ] 구현 전에 새 테스트가 실패하는 것을 확인했다

## ICD · PROTOCOL.md 변경

- [ ] 변경 없음
- [ ] 변경 있음 → `PROTOCOL.md`(버전·13장 변경 이력)와 `docs/m2-icd-notes.md`를 같은 PR에서 함께 고쳤다

## 화면 변경 (WPF)

- [ ] 화면 변경 없음

<!-- 화면이 바뀌면 같은 창 크기로 찍어 아래 표에 붙인다. -->

| Before | After |
| --- | --- |
|  |  |

## 직접 확인한 시나리오

<!-- 실제로 실행해 본 것만 적는다. 예:
- `dotnet run --project Telescope.Simulator -- --scenario storm --seed 42` → 31번째 DATA부터 ILK=1, 돔 CLOSED
- (M4 이후) 시뮬레이터 `--drop-rate 1.0` → 3회 시도 후 FAILED(TIMEOUT)
-->

-

## 확인

- [ ] `dotnet format ObservatoryMonitor.slnx --verify-no-changes` 통과
- [ ] `dotnet build ObservatoryMonitor.slnx` 새 경고 없음
- [ ] `dotnet test ObservatoryMonitor.slnx` 전부 통과
