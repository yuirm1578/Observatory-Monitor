# Observatory Monitor — 가상 천문 관측 장비 모니터링·제어 클라이언트

[![CI](https://github.com/yuirm1578/Observatory-Monitor/actions/workflows/ci.yml/badge.svg)](https://github.com/yuirm1578/Observatory-Monitor/actions/workflows/ci.yml)

망원경·돔·CCD 카메라·기상 센서로 구성된 가상 관측 장비를 TCP로 모니터링하고 제어하는 WPF 클라이언트, 그리고 그 장비를 대신하는 시뮬레이터.

![시뮬레이터(왼쪽)가 보내는 DATA를 WPF 클라이언트(오른쪽)가 받아 표시하는 화면](M1Connected.png)

> **상태:** M1 완료(`v0.1`), M2 진행 중.
> - **지금 실행되는 것:** 시뮬레이터가 1초마다 보내는 DATA를 WPF 클라이언트가 받아 연결 상태와 온도·습도·풍속·고도·방위각을 표시합니다. 시뮬레이터는 `--scenario`로 강풍(인터록)과 CCD 과열(`FAULT`)을 재현합니다.
> - **구현하고 테스트했지만 아직 실행 프로그램에 연결하지 않은 것:** 명령에 따른 상태 전이(ICD 5.2), 명령 검증, 송신 직렬화(`Session`).
>
> ICD는 [`PROTOCOL.md`](PROTOCOL.md) v0.2.3이며, 구현은 아래 [진행 현황](#진행-현황)의 마일스톤 순서로 진행합니다.

## 왜 만들었나

장비 제어 SW는 실장비로 개발하기 어렵습니다. 장비는 비싸고, 라인에 물려 있고, 고장을 일부러 낼 수도 없습니다. 그래서 통신 규격 문서(ICD)를 먼저 정하고, 그 문서만 보고 **장비 대역(시뮬레이터)** 과 **클라이언트**를 각각 구현합니다.

이 프로젝트는 그 개발 방식을 그대로 따라가면서, 실장비로는 만들 수 없는 조건(무응답, 온도 상승, 강풍)을 시뮬레이터로 마음대로 재현해 클라이언트의 오류 처리를 검증하는 것이 목표입니다.

## 구성

```
PROTOCOL.md                  ← ICD: 통신 규격 (먼저 작성, 유일한 기준)
docs/m2-icd-notes.md         ← M2 작업용 ICD 해석·결정 기록
Telescope.Simulator/         ← 콘솔, TCP 서버 — 장비 대역, 상태 머신, 강풍·CCD 과열 시나리오 (나머지 결함 주입은 M4·M5 예정)
Telescope.Simulator.Tests/   ← 시뮬레이터 상태 머신·명령 검증·송신 직렬화·시나리오 테스트 (xUnit)
Observatory.Core/            ← 클라이언트 공통 로직: 연결·DATA 파서 (명령 클라이언트, 알람 엔진, 로그·리플레이는 예정). UI 의존 없음
Observatory.Core.Tests/      ← DATA 파서 테스트 (xUnit)
Observatory.Monitor.Wpf/     ← WPF/MVVM 클라이언트 (View·ViewModel만)
Observatory.Monitor.Probe/   ← Core 연결을 콘솔에서 확인하는 도구
Observatory.Tests/           ← 통합 테스트 자리 (M4에서 채움)
```

```
[Telescope.Simulator.exe]  ←── TCP 5000, 한 줄 = 한 메시지 ──→  [Observatory.Monitor.exe]
```

## 목표 기능 5개

완성했을 때의 목표입니다. 지금 되는 것은 **구현**, 나머지는 예정 마일스톤을 적었습니다.

### 1. 연결 / 상태 표시 — 일부 구현
- **구현:** TCP 연결 상태와 온도·습도·풍속·고도·방위각 실시간 표시
- **M2 예정:** 장비 상태(`IDLE` · `SLEWING` · `TRACKING` · `FAULT`)와 돔 상태 표시 (파싱까지는 구현)
- **M4 예정:** 연결이 끊겼을 때 자동 재접속 (지금은 [연결] 버튼으로 다시 접속)

### 2. 실시간 차트 — M3 예정
- **M3 예정:** CCD 온도, 습도, 풍속을 [LiveCharts2](https://livecharts.dev/)로 실시간 표시
- **M5 예정:** 온도 차트에 이동평균과 ±3σ 관리 한계선 표시

### 3. 알람 — M3 · M5 예정
- **M3 예정:** 임계치 알람 — 값이 WARN/CRIT 한계를 넘으면 화면에 표시하고, 발생·해제 시각과 함께 이력에 보관
- **M5 예정:** 통계 알람 — 직전 60개 샘플의 이동평균 + 표준편차 기반 3σ 이상 감지. 스파이크·급변 검출용이고(통계적 공정 관리, SPC 개념), 완만한 상승은 임계치 알람이 맡습니다.

### 4. 명령 전송 → 응답 대기 → Timeout · Retry · Recovery — M2 진행 중 · M4 예정
- **구현 (시뮬레이터 내부 로직, 실행 프로그램 연결 전):** `SLEW`, `TRACK`, `ABORT`, `OPEN_DOME`, `CLOSE_DOME`, `RESET`의 검증과 상태 전이 판정
- **M2 예정:** 클라이언트에서 명령을 보내고 `ACK`를 받아 화면에 반영
- **M4 예정:** 응답이 없으면 같은 명령 ID로 재전송하고, 서버는 중복 ID(접속 단위 캐시)를 재실행하지 않고 저장된 응답을 돌려줌. 재시도가 모두 실패하면 실제 장비 상태를 확인하고 재접속

### 5. 로그 파일 기록 + 리플레이 — M2 · M5 예정
- **M2 예정:** 송수신한 프로토콜 원문을 타임스탬프와 함께 파일에 기록
- **M5 예정:** 저장된 로그를 라이브와 **같은 파서**로 다시 재생 (×1 / ×5 / ×10)

### 안전 인터록 — 시뮬레이터 발동 구현, 클라이언트 표시와 RESET은 예정
습도 또는 풍속이 한계를 넘으면 시뮬레이터(장비 측)가 상태와 무관하게 스스로 이동·추적을 중단하고 돔을 닫습니다. 클라이언트가 죽어도 장비는 안전 상태로 가고, 해제는 조건 회복 후 사람이 `RESET`을 보내야만 가능합니다.

- **구현:** 시뮬레이터의 습도·풍속 감시와 발동 (`STATE=IDLE`, 5초 동안 돔 닫기, `ILK=1` 래치)
- **구현 (실행 프로그램 연결 전):** `RESET` 해제와 명령 거부 판정
- **예정:** `RESET` 명령 처리와 `EVT` 송신(M2), 클라이언트의 상태·알람 표시(M4)

## 시뮬레이터

장비인 척하는 콘솔 프로그램이자 테스트 도구입니다.

**지금 되는 것**

- 지정한 포트(기본 5000)에서 접속을 기다리고, 1초마다 `DATA` 한 줄을 보냅니다. 동시 접속은 하나만 받습니다.
- 습도·풍속은 평균 근처에서 흔들리고, CCD 온도는 `--ccd-drift`(°C/s)만큼 서서히 오릅니다.
- `--seed`를 주면 접속할 때마다 같은 값 순서를 재현합니다.
- `--scenario`로 장애를 재현합니다. `storm`과 `ccd-fault`는 추적 중(`TRACKING`, 돔 `OPEN`)에 시작하고 접속 후 31번째 `DATA`부터 발동합니다.

| 시나리오 | 동작 |
| --- | --- |
| `normal` (기본) | 대기(`IDLE`, 돔 `CLOSED`) 상태에서 센서값만 변화. 온도가 +5.0 °C에 닿으면 `FAULT` (기본 설정으로 약 20분 뒤) |
| `storm` | 풍속·습도 상승 → 한계를 넘으면 인터록 (`IDLE`, 돔 `MOVING` → `CLOSED`, `ILK=1`) |
| `ccd-fault` | CCD 온도 급상승 → +5.0 °C 이상에서 `FAULT` (돔과 `ILK`는 그대로) |

```
dotnet run --project Telescope.Simulator -- --port 5000 --ccd-drift 0.02 --seed 42
dotnet run --project Telescope.Simulator -- --scenario storm --seed 42
```

**예정**

| 기능 | 용도 | 마일스톤 |
| --- | --- | --- |
| `CMD` 수신, `ACK` 응답, `SLEW` 이동 | 명령·상태 제어 | M2 예정 |
| 무응답 주입 (`--drop-rate`, `--drop-mode`, 콘솔 명령 `drop`) | Timeout · Retry · 중복 처리 검증 | M4 예정 |
| 콘솔 명령 `hang` · `storm` · `fault` | 실행 중에 링크 단절 · 강풍 · CCD 이상 발동 | M4 예정 |
| 콘솔 명령 `spike` | 급변 값 주입 → 3σ 통계 알람 검증 | M5 예정 |

예정 기능의 규격은 [PROTOCOL.md 11장](PROTOCOL.md)에 먼저 정해 두었습니다.

## 프로토콜 한눈에 보기

```
S→C  DATA,TEMP=-19.8,HUM=62,WIND=3.2,ALT=45.0,AZ=180.0,STATE=TRACKING,DOME=OPEN,ILK=0
C→S  CMD,SLEW,ID=17,ALT=60,AZ=200
S→C  ACK,SLEW,OK,ID=17
S→C  EVT,SLEW,DONE,ALT=60.0,AZ=200.0
```

이 중 지금 실제로 오가는 것은 `DATA`이고, `CMD`·`ACK`·`EVT`는 M2에서 연결합니다.

전체 규격(메시지 형식, 상태 전이, 인터록, 알람, 로그 형식)은 [`PROTOCOL.md`](PROTOCOL.md)를 참고하세요. 개념·명명은 ASCOM 인터페이스를 참고했으며, 대응표는 PROTOCOL.md 12장에 있습니다. (이 프로젝트의 전송 방식은 Alpaca REST가 아니라 TCP 라인 프로토콜입니다.)

## 기술 스택

| 구분          | 사용                                                                                          | 상태      |
| ------------- | --------------------------------------------------------------------------------------------- | --------- |
| 언어 / 런타임 | C# / .NET 10                                                                                  | 사용 중   |
| 클라이언트    | WPF, MVVM (`ObservableObject`·`RelayCommand` 직접 구현)                                       | 사용 중   |
| 통신          | TCP (`System.Net.Sockets`)                                                                    | 사용 중   |
| 테스트        | xUnit 단위 테스트                                                                             | 사용 중   |
| 테스트        | 시뮬레이터를 같은 프로세스에서 띄우는 통합 테스트                                             | M4 예정   |
| 차트          | LiveCharts2                                                                                   | M3 예정   |
| 시간          | `TimeProvider` 주입 — Timeout·하트비트·3σ·리플레이를 테스트에서 시간 조작으로 검증            | M4 예정   |

## 실행 방법

Windows와 .NET 10 SDK가 필요합니다. 리포지토리 루트에서 터미널 두 개로 실행합니다.

1. 시뮬레이터 실행

   ```
   dotnet run --project Telescope.Simulator
   ```

2. WPF 클라이언트 실행 후 [연결] 클릭 (`127.0.0.1:5000`으로 접속)

   ```
   dotnet run --project Observatory.Monitor.Wpf
   ```

시뮬레이터는 `Ctrl+C`로 종료합니다. 클라이언트의 접속 주소는 아직 고정이므로 시뮬레이터 포트는 기본값 5000을 씁니다.

## 진행 현황

- [x] ICD 초안 (`PROTOCOL.md`)
- [x] M0: 리포 세팅, PROTOCOL.md(ICD v0.1)
- [x] M1: 시뮬레이터 → WPF 클라이언트 end-to-end (v0.1)
- [ ] **M2 명령·상태** — 상태 머신(ICD 5.2), `SLEW`/`TRACK`/`ABORT`/돔 명령과 `ACK`, 명령 UI, 원문 로그 기록
  - [x] 시뮬레이터 상태 전이 테이블(명령·이벤트)과 명령 검증 순서
  - [x] 시뮬레이터 `Session`의 송신 직렬화 (`SendLineAsync`)
  - [ ] 수신 루프와 실행 프로그램 연결, SLEW 이동과 `EVT,SLEW,DONE`
  - [ ] 클라이언트 명령 전송·ACK 매칭, 원문 로그, 명령 UI
- [ ] **M3 차트·임계치 알람** — LiveCharts2 실시간 차트, WARN/CRIT 알람과 이력
- [ ] **M4 Timeout · Retry · Recovery + 인터록** — 결함 주입, 중복 ID 처리, 재접속, 인터록·FAULT, 통합 테스트 4종
  - [x] 시뮬레이터 `storm`·`ccd-fault` 시나리오와 인터록·`FAULT` 발동
- [ ] **M5 리플레이 · 3σ** — 로그 리플레이(×1 → ×5/×10), 통계 알람과 관리도
- [ ] **M6 마감** — 스크린샷·GIF, 5분 시연 시나리오, `v1.0`
- [ ] (선택) ASCOM Alpaca(HTTP REST) 어댑터 — 이 프로젝트의 전송 방식은 TCP 라인 프로토콜이고, Alpaca는 이후 어댑터로 얹을 계획입니다

## 테스트

현재 xUnit 테스트 **352개** (DATA 파서 108, 시뮬레이터 244):

```
dotnet test ObservatoryMonitor.slnx
```

| 대상 | 개수 | 내용 |
| --- | --- | --- |
| DATA 파서 | 108 | PROTOCOL.md 예제 줄을 그대로 넣는 골든 샘플, 잘못된 입력 |
| 상태 머신 | 129 | 상태 전이 표 한 줄 = 테스트 한 케이스 (구현 테이블에서 생성하지 않고 ICD 표를 보고 손으로 옮김) |
| 명령 검증 | 75 | 오류 검증 순서, 범위 경계값 |
| 송신 직렬화 | 13 | 실제 루프백 소켓으로 동시 송신·끊김·취소 확인 (`Session` 8, 테스트 도우미 5) |
| 시나리오 | 27 | 옵션 파싱, 기존 출력 보존, 발동 시점, 인터록·`FAULT` 경계값, 돔 닫힘 시간 |

`Observatory.Tests`에는 M4 통합 테스트 자리로 둔 빈 테스트가 1개, `Observatory.Core.Tests`에는 아직 구현하지 않은 CMD/ACK 매칭·Timeout·Retry 테스트 자리 5개(Skip)가 있어 `dotnet test` 합계는 358개(통과 353, 건너뜀 5)로 나옵니다.

- **단위** (M3·M5 예정): 알람 히스테리시스, 3σ 경계 케이스
- **통합** (M4 예정, 시뮬레이터를 같은 프로세스에서 임의 포트로 띄움):
  1. `drop 1.0` → 3회 시도 후 `FAILED(TIMEOUT)`
  2. ACK만 유실(`--drop-mode ack`) → 명령이 중복 실행되지 않음
  3. `hang` → 링크 단절 감지, 재접속, 상태 동기화
  4. `storm` → 인터록 발동, `RESET` 전까지 `ERR=INTERLOCK`

## 설계 메모

설계 원칙입니다. 아직 구현하지 않은 것은 예정 마일스톤을 적었습니다.

- **ICD 먼저:** 시뮬레이터와 클라이언트는 서로의 코드를 보지 않고 `PROTOCOL.md`만 보고 구현합니다. 규격이 바뀌면 문서를 먼저 고칩니다.
- **인터록은 장비 측 (발동 구현, 해제는 예정):** 안전 정지는 클라이언트 연결과 무관하게 동작해야 하므로 서버에 둡니다.
- **재시도는 멱등하게 (M4 예정):** 무응답이 "명령 미수신"인지 "ACK만 유실"인지 클라이언트는 알 수 없으므로, 명령 ID로 중복 실행을 막습니다.
- **로그는 원문 그대로 (M2·M5 예정):** 파싱 결과가 아니라 송수신한 줄을 저장해서, 리플레이가 실제 수신 경로를 그대로 검증합니다.
- **코드는 공유하지 않기:** 시뮬레이터와 클라이언트는 파서를 각자 구현하고, 규격 적합성은 ICD 예제 줄을 테스트에 그대로 넣어 확인합니다. 지금은 클라이언트의 DATA 파서에 적용했고, 시뮬레이터의 CMD 파서는 M2에서 같은 방식으로 확인합니다.
- **시간은 주입하기 (M4 예정):** Timeout·하트비트·3σ 창·리플레이가 같은 시계 추상화(`TimeProvider`)를 쓰므로, 테스트에서 시간을 조작해 재현할 수 있고 리플레이는 로그의 시각으로 동작합니다.
- **알람 역할 분담 (M3·M5 예정):** 완만한 상승은 임계치 알람, 급변은 3σ 통계 알람이 맡습니다 (PROTOCOL.md 9장).
- MVVM: `ObservableObject`(PropertyChanged), `RelayCommand`(ICommand)를 직접 구현
- 스레드: `LineReceived`/`StateChanged`가 UI 스레드에서 발생함을 `CheckAccess()`로 확인.
  이는 Core가 `ConfigureAwait(false)`를 쓰지 않는다는 가정에 의존하므로 M4에서 재검증 예정
- DATA 파싱: 키 기반 딕셔너리 파서, xUnit 단위 테스트 108개
- 상태 머신: 소켓·시간과 무관한 순수 함수. ICD 5.2 표 한 줄 = 테이블 한 줄로 옮기고, 부수효과는 실행하지 않고 Action 값으로 돌려줌. ICD에 없는 조합의 처리는 [`docs/m2-icd-notes.md`](docs/m2-icd-notes.md)에 결정 번호로 기록

## M1 결과 (v0.1)

시뮬레이터(TCP 5000)가 1초마다 보내는 DATA를 WPF 클라이언트가 받아
연결 상태와 TEMP·HUM·WIND·ALT·AZ를 표시합니다.

연결된 화면은 맨 위에 있습니다. 아래는 연결 이전과 연결 실패 화면입니다.

![연결 이전](M1연결이전.png)
![연결 실패](M1Faulted.png)

### 구조
Observatory.Monitor.Wpf(View·ViewModel) → Observatory.Core(연결·파서) 한 방향 의존.
Core는 WPF를 모르며, 화면 상태는 ViewModel이 이벤트를 구독해 갱신합니다.

### 검증
수동 시나리오 8개(미연결 실행, 연결 실패 복귀, 연속 클릭 방지, 시뮬레이터 종료·재연결,
창 닫기 시 프로세스 종료, 상태 색)를 확인했습니다.

## 부록: Landsat 영상 보정 실습
공개 Landsat 9 영상으로 대기 상단 반사율 변환과 기하보정 절차를 실습했습니다.
인위적으로 왜곡한 영상을 기준점 20개로 복원했고,
검사점 10개의 RMSE는 14.53픽셀에서 0.67픽셀로 줄었습니다.

[요약 PDF](landsat-correction/out/summary.pdf) · [작업 기록](landsat-correction/LOG.md)
