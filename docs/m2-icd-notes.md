\# M2 시뮬레이터 — ICD 옮겨 적기 및 결정 사항



> 임시 메모 (`docs/m2-icd-notes.md`). M2 종료 시 정리한다.

> \*\*ICD(PROTOCOL.md)에 합치지 않는다.\*\* ICD는 확정된 내용만 담는 유일한 기준이고, 이 메모에는 제안·미정이 섞여 있다.

> 출처: PROTOCOL.md v0.2. 1장은 원문을 옮겼고, 2\~4장은 해석과 결정이다.

>

> 표기: \*\*\[ICD]\*\* 원문에 명시 / \*\*\[ICD 7.1]\*\* 명령 허용 상태 표에서 도출 / \*\*\[결정]\*\* ICD에 없어 직접 정함 (확정 전까지 제안)



## 1. ICD 원문 옮김

### 5.1 STATE

| 값 | 의미 |
| --- | --- |
| `IDLE` | 대기. 이동·추적 없음 |
| `SLEWING` | 지정 좌표로 이동 중 |
| `TRACKING` | 목표 추적 중 (관측 상태) |
| `FAULT` | 장비 이상. `RESET` 전까지 이동·추적 명령 거부 |

### 5.2 상태 전이

| 현재 | 이벤트 | 다음 |
| --- | --- | --- |
| `IDLE` | `CMD,SLEW` 수락 | `SLEWING` |
| `IDLE` | `CMD,TRACK` 수락 | `TRACKING` |
| `SLEWING` | 목표 도착 | `TRACKING` |
| `SLEWING` `TRACKING` | `CMD,ABORT` | `IDLE` |
| `SLEWING` `TRACKING` | 인터록 발동 | `IDLE` (+ 돔 닫기, `ILK=1`) |
| `IDLE` | 인터록 발동 | `IDLE` 유지 (+ 돔 닫기, `ILK=1`) |
| 임의 | 장비 이상 (`TEMP ≥ +5.0 °C`, 9.1) | `FAULT` |
| `FAULT` | `CMD,RESET` 수락 (`TEMP < 0.0 °C`일 때만. 아니면 `ERR,CODE=NOT_CLEARED`) | `IDLE` |

부기 규칙:

- `SLEWING` 중 새 `CMD,SLEW`는 `BUSY`로 거부한다. 좌표를 바꾸려면 `ABORT` 후 재명령.
- 이동 속도(초안): 시뮬레이터가 **최대 2 deg/s**로 선형 이동한다.
- `FAULT` 중 인터록이 발동하면 `FAULT`를 유지한 채 돔 닫기·`ILK=1`만 수행한다 (6장).
- `RESET`은 `FAULT`와 `ILK`를 **함께** 해제하려 시도한다. 둘 중 하나라도 회복 전이면 `NOT_CLEARED`로 거부하고 어느 것도 해제하지 않는다.

### 6장 안전 인터록 (M2 관련 부분)

- 인터록은 장비 측(Server)에서 수행한다.
- 기본 한계값(초안, 시뮬레이터 옵션으로 변경): 습도 `HUM ≥ 85`, 풍속 `WIND ≥ 12.0`.
- **`STATE`와 무관하게** 발동한다 (`IDLE` 중에도 돔은 닫는다). 이미 `ILK=1`이면 재발동과 `EVT` 중복 송신은 하지 않는다.
- 발동 시 서버 동작 (순서대로):
  1. 이동·추적 중이면 중단 → `STATE=IDLE` (`IDLE`이면 그대로, `FAULT`이면 `FAULT` 유지)
  2. 돔 닫기 시작 (`DOME=MOVING` → `CLOSED`). 이미 `CLOSED`면 생략
  3. `ILK=1` 래치
  4. `EVT,INTERLOCK,ACTIVE,REASON=HUM|WIND` 송신
- 해제 조건: 습도·풍속이 한계 아래로 회복(`HUM < 85`, `WIND < 12.0`)**되고** 클라이언트가 `CMD,RESET`을 보낸 뒤에만 `ILK=0`. 회복 전에 `RESET`을 받으면 `NOT_CLEARED`로 거부. 자동 해제 금지.
- `ILK=1` 동안 `SLEW`, `TRACK`, `OPEN_DOME`은 `INTERLOCK`으로 거부한다.

### 7.1 명령 목록

| 명령 | 인자 | 설명 | 허용 상태 |
| --- | --- | --- | --- |
| `SLEW` | `ALT`, `AZ` | 지정 좌표로 이동 | `IDLE` |
| `TRACK` | – | 현재 좌표 추적 시작 | `IDLE` |
| `ABORT` | – | 이동·추적 중단 | `SLEWING` `TRACKING` |
| `OPEN_DOME` | – | 돔 열기 | `ILK=0` |
| `CLOSE_DOME` | – | 돔 닫기 | 항상 |
| `RESET` | – | `FAULT`/인터록 해제 (원인이 회복된 경우에만, 5.2·6장) | `FAULT` 또는 `ILK=1` |

인자 범위: `ALT` 0 ~ 90, `AZ` 0 ≤ AZ < 360. 범위 밖은 `OUT_OF_RANGE`.

### 7.2 형식과 ERR 코드

```
C→S  CMD,SLEW,ID=17,ALT=60,AZ=200
S→C  ACK,SLEW,OK,ID=17
S→C  ACK,SLEW,ERR,ID=17,CODE=BUSY
```

| CODE | 의미 |
| --- | --- |
| `BUSY` | 현재 상태에서 수행 불가 (이동 중 등) |
| `INVALID_ARG` | 인자 누락·형식 오류 |
| `OUT_OF_RANGE` | 인자 범위 초과 |
| `INTERLOCK` | 인터록 래치 중 |
| `FAULT` | 장비 FAULT 상태 |
| `UNKNOWN_CMD` | 정의되지 않은 명령 |
| `NOT_CLEARED` | `RESET` 시 해제 조건 미회복 (5.2, 6장) |

### 3장·7.3 중 서버 처리에 관련된 규칙

- 형식 위반 줄은 **무시하고 로그에 남긴다. 연결은 끊지 않는다.** 1줄 최대 256바이트, 종단 `\n` (`\r`이 있으면 제거).
- 서버는 최근 처리한 `ID` 32개를 기억한다. 같은 `ID`의 `CMD`가 다시 오면 **다시 실행하지 않고** 저장해 둔 `ACK`를 재송신한다. 캐시는 **접속(세션) 단위**이며 접속이 끊기면 비운다.

### 8장 EVT

| 이벤트 | 예 | 발생 시점 |
| --- | --- | --- |
| `SLEW` | `EVT,SLEW,DONE,ALT=60.0,AZ=200.0` | 이동 완료 |
| `INTERLOCK` | `EVT,INTERLOCK,ACTIVE,REASON=HUM` | 인터록 발동 |
| `INTERLOCK` | `EVT,INTERLOCK,CLEARED` | `RESET`으로 해제 |
| `FAULT` | `EVT,FAULT,ACTIVE,REASON=CCD_OVERTEMP` | FAULT 진입 |

`EVT`는 `ACK` 없이 송신하며, 유실돼도 다음 `DATA`의 `STATE`·`ILK`로 복구할 수 있어야 한다.

### 11장 중 M2 관련

- 무응답의 정의: `ack` = 명령은 실행하되 `ACK`만 송신하지 않는다 / `cmd` = 수신 자체를 버린다. 기본 유형 `both`는 두 유형을 50%씩 무작위로 섞는다.
- `--drop-rate`는 **기본 0** (이 작업에서 변경). Retry 검증 시 `0.03` 등을 지정한다.
- `ALT`, `AZ`: `SLEWING` 중 최대 2 deg/s 선형 이동, 도착 시 목표값에 스냅. `AZ`는 최단 경로 회전.
- `TRACKING` 중 `AZ`는 초당 0.004 deg 증가.

## 2. (상태 × 명령) → 결과

응답은 모두 `ACK,<명령>,OK|ERR,ID=n[,CODE=...]` 형식이다. 상태가 바뀌지 않는 거부는 "상태 불변"이다.

| 상태 | SLEW | TRACK | ABORT | RESET |
| --- | --- | --- | --- | --- |
| `IDLE` (ILK=0) | OK → `SLEWING` [ICD] | OK → `TRACKING` [ICD] | ERR `BUSY` [ICD 7.1, 결정] | ERR `BUSY` [ICD 7.1, 결정] |
| `IDLE` (ILK=1) | ERR `INTERLOCK` [ICD 6장] | ERR `INTERLOCK` [ICD 6장] | ERR `BUSY` [ICD 7.1, 결정] | 회복됐으면 OK(`ILK=0`, `IDLE` 유지), 아니면 ERR `NOT_CLEARED` [ICD 6장] |
| `SLEWING` | ERR `BUSY` [ICD 5.2] | ERR `BUSY` [ICD 7.1, 결정] | OK → `IDLE` [ICD 5.2] | ERR `BUSY` [ICD 7.1, 결정] |
| `TRACKING` | ERR `BUSY` [ICD 7.1, 결정] | ERR `BUSY` [ICD 7.1, 결정] | OK → `IDLE` [ICD 5.2] | ERR `BUSY` [ICD 7.1, 결정] |
| `FAULT` | ERR `FAULT` [ICD 5.1, 결정] | ERR `FAULT` [ICD 5.1, 결정] | ERR `FAULT` [결정] | 회복됐으면 OK → `IDLE`, 아니면 ERR `NOT_CLEARED` (어느 것도 해제 안 함) [ICD 5.2] |

- `SLEWING` 상태에서 `ILK=1`은 발생하지 않는다 (인터록 발동 시 `IDLE`로 내려간다).
- `RESET` 회복 조건: `FAULT` 중이면 `TEMP < 0.0 °C`, `ILK=1`이면 `HUM < 85` 그리고 `WIND < 12.0`. **활성인 조건이 하나라도 미회복이면** `NOT_CLEARED`이고 아무것도 해제하지 않는다.
- `OPEN_DOME`(`FAULT`면 `FAULT`, `ILK=1`이면 `INTERLOCK`, 그 외 OK)과 `CLOSE_DOME`(항상 OK)은 결정 #11로 M2 상태 머신 범위에 포함했다. 두 명령 모두 `STATE`를 바꾸지 않는다.



\## 3. 결정 사항



> 상태: \*\*제안\*\*. 확정되면 "제안"을 지운다. 이견이 있는 줄만 고친다.



1\. \*\*2 deg/s 해석\*\* — 축별 속도로 한다. ICD 11.2가 `ALT`, `AZ`를 각각 "최대 2 deg/s 선형 이동, 도착 시 목표값에 스냅"으로 적고 있어 축별 해석과 맞는다 (총 각거리 속도라고 명시한 곳은 없다). 각 축은 독립적으로 움직이고, 도착은 두 축이 모두 목표에 닿은 시점이다 (소요 시간 = max(|ΔALT|, |ΔAZ|) / 2, `ΔAZ`는 최단 호). 틱마다 `min(남은 거리, 2 × Δt)`만큼 이동하고 마지막 틱에 스냅한다. \[ICD 11.2 근거, 축별 해석은 결정]

2\. \*\*표에 없는 (상태, 명령) 조합\*\* — ICD 7.1의 "허용 상태"를 기준으로 삼는다. 허용 상태 밖이면 상태를 바꾸지 않고 `ERR`로 거부한다. 코드는 `FAULT` 상태면 `FAULT`, `ILK=1`이고 `SLEW`/`TRACK`/`OPEN\_DOME`이면 `INTERLOCK`, 그 외는 `BUSY`(7.2 "현재 상태에서 수행 불가")를 쓴다. 신규 코드는 만들지 않는다. 둘 다 해당하면 `FAULT`가 `INTERLOCK`보다 우선한다. (이전 제안인 "`ABORT`·`RESET` no-op 수락"은 7.1과 충돌해 폐기.) \[ICD 7.1 + 결정]

3\. \*\*검증 순서\*\* — ① 줄 파싱 실패·`ID` 없음 → 무시하고 로그, `ACK` 없음 (3장) ② `ID` 캐시 적중 → 저장된 `ACK` 재송신, 재실행 없음 (7.3) ③ `UNKNOWN\_CMD` ④ `INVALID\_ARG` ⑤ `OUT\_OF\_RANGE` ⑥ 상태 검사 (`FAULT` > `INTERLOCK` > `BUSY`). 오류 `ACK`도 캐시에 저장한다. 이유: 상태와 무관한 명령 오류는 어떤 상태에서도 같은 응답이 나와야 클라이언트·테스트가 예측 가능하다. \[순서는 ICD 미정의, 결정]

4\. \*\*방위각 0/360 경계\*\* — 최단 경로로 이동한다 \[ICD 11.2]. 정확히 180° 차이면 +방향 \[결정]. 입력 `AZ=360`은 `OUT\_OF\_RANGE` (0 ≤ AZ < 360) \[ICD 7.1]. 이동·추적 결과 `AZ`는 항상 \[0, 360)으로 정규화한다 (예: 359.9에서 +0.2 → 0.1) \[결정].

5\. \*\*도착 후 상태 / 도착 시 EVT\*\* — 도착하면 `STATE=TRACKING`이 되고, 좌표를 목표값으로 스냅한 뒤 `EVT,SLEW,DONE,ALT=..,AZ=..`를 1회 송신한다. \[ICD 5.2, 8장]

6\. \*\*SLEW 중 ABORT 시 EVT\*\* — `EVT`를 보내지 않는다. `ACK,ABORT,OK,ID=n`만 응답하고 즉시 정지, 현재 `ALT`/`AZ`를 유지한 채 `STATE=IDLE`. 클라이언트는 다음 `DATA`의 `STATE`로 확인한다. 이유: 8장 EVT 목록에 취소 이벤트가 없고 `SLEW,DONE`은 "이동 완료"용이다. \[ICD 8장 근거, 해석은 결정]

7\. \*\*(추가 제안) 무응답 주입 위치\*\* — `cmd` 유형은 줄 수신 직후 폐기 (캐시·실행 없음), `ack` 유형은 실행하고 캐시에 저장한 뒤 `ACK` 송신만 생략한다. 재전송된 같은 `ID`가 오면 캐시의 `ACK`를 재송신하며, 이 재송신에도 같은 확률로 무응답을 적용한다. 구현은 M2 후반. \[ICD 11.1 근거, 위치는 결정]

8. **`SLEWING`이 아닐 때 목표 도착** — 무시한다. 상태를 유지하고 Actions(EVT 포함)를 내보내지 않는다. 이유: ICD 5.2에 목표 도착 행은 `SLEWING`뿐이고, `EVT,SLEW,DONE`은 이동 완료(결정 #5)에만 의미가 있다. [결정, ICD v0.2.2 반영]

9. **`FAULT` 중 장비 이상 재감지** — 상태를 유지하고 Actions를 내보내지 않는다 (`EVT,FAULT,ACTIVE` 재송신 없음). 이유: 8장의 FAULT EVT는 "FAULT 진입" 시점에만 나가고, 6장의 인터록 중복 EVT 금지와 같은 원리다. [결정, ICD v0.2.2 반영]

10. **인터록 발동 시 돔 닫기** — 상태 머신은 돔 상태와 무관하게 항상 `CloseDome`을 내보내고, 돔이 이미 `CLOSED`면 `DeviceModel`이 무시한다 (6장 "이미 `CLOSED`면 생략"은 모델에서 지킨다). 이유: `DeviceSnapshot`에 돔 필드를 늘리지 않는다. [결정, 시뮬레이터 내부라 ICD 변경 없음]

11. **돔 명령을 `Decide`에서 처리** — M2 상태 머신 1단계에 포함한다. `CLOSE_DOME`은 상태·`ILK`와 무관하게 OK + `CloseDome`. `OPEN_DOME`은 `FAULT`가 아니고 `ILK=0`이면 OK + `OpenDome`, `ILK=1`이면 `INTERLOCK`, `FAULT`이면 `ILK`와 무관하게 `FAULT`(결정 #2 우선순위). **`FAULT` 중 `OPEN_DOME`은 안전상 거부한다.** 7.1의 허용 조건은 `ILK=0`뿐이라 글자 그대로는 `FAULT` 중에도 허용되지만, 장비 이상 중에 돔을 여는 것은 장비 보호에 맞지 않는다. `CLOSE_DOME`은 안전 쪽 동작이므로 `FAULT` 중에도 허용한다. [결정, ICD v0.2.2 반영 (5.1·7.1)]

12. **`SLEW` 인자 숫자 형식** — `ALT`/`AZ`는 부호와 `.` 소수점만 허용하는 10진수로 파싱한다 (`InvariantCulture`). 공백, `,` 소수점, 지수 표기(`1e1`), `NaN`/`Infinity`는 `INVALID_ARG`다. `-0`은 0으로 받는다. 인자 검사는 인자가 있는 `SLEW`에만 하고, 다른 명령에 붙어 온 키와 `ID`는 모르는 키로 무시한다. 이유: ICD 3장이 숫자를 "`.` 소수점의 10진수"로, 모르는 키는 무시하도록 정하고 있어 이 해석은 ICD 범위 안이다. [ICD 3장 해석, 결정. ICD 변경 없음]



### 클라이언트 명령 (M2 블록 2, 2026-12-20)

#13~#23은 `Observatory.Core`의 명령 클라이언트(CMD 송신·ACK 매칭·Timeout·Retry) 결정이다. 근거는 ICD v0.2.4 7.2~7.4와 10.1이다. 실제 연결 송신, 원문 로그 파일, `COMM_TIMEOUT` 알람, 재접속은 이 범위 밖이다.

13. **소켓을 모르는 클라이언트** — `CommandClient`는 생성자로 줄 송신 함수(`Func<string, CancellationToken, Task>`), `TimeProvider`, 옵션(Timeout·최대 시도 횟수), SYS 줄 콜백(`Action<string>?`)을 받는다. 받은 줄은 `bool TryHandleLine(string line)`으로 넘겨받고, `ACK` 줄이면 매칭 여부와 상관없이 true를 돌려준다. 이유: ACK 매칭·Timeout·Retry를 소켓 없이 가짜 송신기와 가짜 시계로 테스트하기 위해서다. [결정, ICD 변경 없음]

14. **매칭 기준은 `ID`와 `NAME` 둘 다** — 대기 중인 명령과 `ID`, 명령 이름이 모두 같을 때만 짝짓는다. `ACK,TRACK,OK,ID=17`은 대기 중인 `SLEW` `ID=17`에 붙이지 않고 무시한 뒤 SYS 줄을 남긴다(#20). [ICD 7.2 `ACK`는 같은 `ID`를 되돌려준다, 이름 확인은 결정]

15. **`ID`는 연결마다 1부터 증가** — `CommandClient`는 연결 하나에 하나씩 만든다. ICD 7.3의 서버 `ID` 캐시가 접속(세션) 단위인 것과 같은 범위다. 재시도 때는 처음 보낸 줄을 **문자열 그대로** 다시 보낸다(`ID` 재사용). [ICD 7.2·7.3, 생성 단위는 결정]

16. **in-flight 중 새 명령은 즉시 거부** — 큐는 두지 않는다. 대기 중인 명령이 있으면(재시도 중 포함) 줄을 보내지 않고 `ID`도 쓰지 않으며 `InFlightRejected`를 돌려준다. 버튼을 막는 것은 UI(IsBusy)의 몫이고, 이 거부는 안전망이다. [ICD 7.4 "비활성화하거나 큐", 거부를 고른 것은 결정]

17. **타이머는 줄을 보내기 직전에 건다** — 대기 상태(`ID`, `NAME`, 결과를 받을 `TaskCompletionSource`)는 첫 송신 **전에** lock 안에서 등록한다. 시도마다 `Task.Delay(timeout, timeProvider, ct)`를 먼저 만들고, 보낸 다음 ACK와 타이머 중 먼저 끝나는 쪽을 기다린다. ACK가 이기면 그 시도의 타이머는 취소한다. `TaskCompletionSource`는 `RunContinuationsAsynchronously`로 만든다. 이유: 송신 도중에 ACK가 먼저 와도 짝을 잃지 않고, 가짜 시계 테스트가 "보낸 줄을 받은 뒤 `Advance`" 순서로 경합 없이 돈다. [결정]

18. **같은 `ID`의 `ACK`는 몇 번째 시도 중에 와도 성공** — 서버의 멱등 캐시(ICD 7.3)가 재실행을 막기 때문이다. `ERR` `ACK`도 응답이므로 재시도하지 않고 `DeviceError(CODE)`로 끝낸다. 같은 `ACK`가 두 번 와도 결과는 한 번만 정해진다. [ICD 7.3 근거, 결정]

19. **대기가 끝난 뒤 온 `ACK`는 무시** — 결과를 바꾸지 않고 SYS 줄만 남긴다. 3회 실패 뒤 늦게 온 `ACK`도 같다. "ACK만 유실됐는지"는 M4 Recovery에서 `DATA`의 `STATE`로 판단한다(ICD 7.3 Recovery 2). [결정]

20. **SYS 줄 내용** — 타임스탬프와 `SYS` 접두어는 나중에 로그 싱크가 붙이고, 콜백에는 본문만 넘긴다.
    - `TIMEOUT id=n attempt=k` (ICD 10.1 예시와 같은 형식)
    - `FAILED id=n reason=TIMEOUT attempts=3`
    - `ACK_IGNORED id=n name=X reason=NO_PENDING|ID_MISMATCH|NAME_MISMATCH|DUPLICATE` (`DUPLICATE`: 결과가 이미 정해진 뒤 같은 명령의 `ACK`가 또 옴, #18. 2026-12-20 커밋 3에서 추가)
    - `ACK_INVALID reason=...` (`ACK`로 시작하지만 형식이 틀린 줄)

    [ICD 10.1 형식 근거, 나머지 키는 결정]

21. **취소와 송신 예외** — 어느 경우든 대기 상태를 비우고 예외를 그대로 올린다(`OperationCanceledException`, `IOException` 등). 결과(`CommandResult`)로 바꾸지 않는다. [결정]

22. **CMD 숫자 서식** — `SLEW`의 `ALT`/`AZ`는 `InvariantCulture`의 고정 소수점(`0.##`)으로 쓴다. 기본 서식은 아주 작은 값을 `1E-05`처럼 지수로 써서 시뮬레이터가 `INVALID_ARG`로 거부한다(결정 #12). `NaN`·`Infinity`는 줄을 만들 때 거부한다(예외). 정수 값은 소수점 없이 나간다: `Slew(60, 200)`, `ID=17` → `CMD,SLEW,ID=17,ALT=60,AZ=200` (ICD 7.2 예시). [ICD 3장·7.2, 결정 #12의 클라이언트 쪽 짝]

23. **반올림 자리는 소수 둘째 자리** — `0.##`은 소수 둘째 자리까지 남기고 셋째 자리에서 반올림한다(중간값은 0에서 먼 쪽). .NET 10(SDK 10.0.116)에서 확인한 값:

    | 입력 | 출력 | 메모 |
    | --- | --- | --- |
    | `60.125` | `60.13` | |
    | `2.675` | `2.68` | |
    | `359.994` | `359.99` | |
    | `359.996` | `360` | 서버가 `OUT_OF_RANGE`로 거부 (0 ≤ AZ < 360) |
    | `-0.001` | `-0` | 서버가 0으로 받음 (결정 #12) |
    | `1E-05` | `0` | 지수 표기 없음 |

    줄을 만드는 쪽은 범위를 검사하지 않는다. 반올림 결과가 범위 밖이면 서버의 `OUT_OF_RANGE` 응답을 그대로 받는다. 이유: 0.01° 단위는 이 장비 모델에서 충분하고(`DATA`의 `ALT`/`AZ`는 소수 첫째 자리), 자릿수를 늘려도 경계 반올림 문제는 위치만 옮겨 간다. 테스트는 위 표의 줄을 골든 샘플로 쓴다. [결정]


\## 4. 구현 전에 확인할 점



\- \*\*ICD 표기 불일치:\*\* 6장의 `ERR=INTERLOCK`과 `ACK,RESET,ERR,CODE=NOT\_CLEARED`(`ID` 없음)는 7.2 형식(`ACK,<NAME>,ERR,ID=n,CODE=...`)으로 해석한다. → ICD v0.2.4(2026-12-20)에서 정정했다.

\- \*\*`SLEWING` 중 `FAULT` 진입:\*\* ICD에 이동 처리 규정이 없다. 이동 정지·위치 유지로 가정한다 (인터록은 6장에서 "이동 중단"이 명시되어 있다).

\- \*\*`RESET` 원자성 테스트 4건:\*\* FAULT만 / ILK만 / 둘 다 회복 / 둘 다 활성이고 한쪽만 회복. 마지막은 `NOT\_CLEARED`이며 `STATE`와 `ILK` 모두 변하지 않아야 한다.

\- \*\*256바이트 초과 줄:\*\* ICD는 길이 초과 처리를 정하지 않았다. 형식 위반(3장)과 같게 무시하고 로그를 남기는 것으로 가정한다.

\- \*\*재접속:\*\* `Program.cs`가 접속마다 `DeviceModel`을 새로 만든다. 상태는 `IDLE`로 초기화되고 `ID` 캐시도 비워져 7.3(세션 단위)과 일치한다. 인터록·FAULT가 접속 사이에 유지되지 않는 점은 의도한 동작인지 확인한다.

\- \*\*송신 직렬화:\*\* M2에서 `ACK`/`EVT`/`DATA`가 한 스트림에 동시에 쓰이므로 단일 writer로 직렬화한다.

\- \*\*ICD 미결정(14장):\*\* `TRACKING` 도착 판정은 정확히 스냅, `RESET` 시 돔은 자동으로 열지 않음. 위 결정이 확정되면 ICD v0.3 본문과 13장 변경 이력에 반영한다 ("문서를 먼저 고친 뒤 코드").

- **ICD v0.2.2 반영 (2026-12-05):** 결정 #8(목표 도착은 `SLEWING`에서만 의미), 결정 #9(`FAULT` 중 재감지 시 EVT 재송신 없음), 결정 #11(`FAULT` 중 `OPEN_DOME`은 `ERR,CODE=FAULT`. 7.1 허용 상태를 "`ILK=0`이고 `FAULT` 아님"으로 고침). 셋 다 클라이언트가 받는 `EVT`·`ACK`에 영향을 주므로 ICD를 먼저 고쳤다 (PROTOCOL.md 상태 규칙 "문서를 먼저 고친 뒤 코드"). 결정 #10은 시뮬레이터 내부 구현이라 메모로 충분하다.



