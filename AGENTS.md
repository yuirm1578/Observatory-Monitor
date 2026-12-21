# AGENTS.md — 이 리포에서 작업하는 규칙

이 리포에서 코드를 쓰거나 고치는 사람과 도구가 모두 따르는 규칙이다.
각 규칙 끝의 표시는 어떻게 지켜지는지를 뜻한다.

- **[빌드로 강제됨]** 어기면 `dotnet build`가 오류를 낸다 (`Directory.Build.targets`)
- **[분석기로 강제됨]** `.editorconfig`·분석기가 경고를 내고, CI의 `dotnet format --verify-no-changes`가 실패한다
- **[CI로 강제됨]** GitHub Actions(`.github/workflows/ci.yml`)가 push·PR마다 확인한다
- **[PR 템플릿]** `.github/pull_request_template.md`의 체크 항목으로 확인한다
- **[사람이 확인]** 기계로 검사하지 않는다. 리뷰에서 본다

## 1. 기준 문서

- `PROTOCOL.md`가 통신 규격(ICD)의 **유일한 기준**이다. 시뮬레이터와 클라이언트는 서로의 코드를 보지 않고 이 문서만 보고 구현한다.
- `docs/m2-icd-notes.md`는 ICD 해석과, ICD에 없는 조합을 직접 정한 **결정 번호(#1~)** 기록이다. ICD에 합치지 않는다.
- ICD가 바뀌면 **문서를 먼저** 고친다: `PROTOCOL.md`(본문, 13장 변경 이력의 버전 행) → `docs/m2-icd-notes.md`(해당 결정·해석) → 코드·테스트. 셋을 같은 PR에 담는다. **[PR 템플릿]**
- `docs/harness-todo.md`: 아직 남은 분석기 경고와 검증 장치 할 일.

## 2. 프로젝트 구조와 책임

솔루션: `ObservatoryMonitor.slnx` (.NET 10, `Directory.Build.props`의 공통 설정을 모든 프로젝트가 받는다)

| 프로젝트 | 종류 | 참조 | 책임 |
| --- | --- | --- | --- |
| `Telescope.Simulator` | 콘솔 (`net10.0`) | 없음 | 장비 대역. TCP 서버(기본 5000, 동시 1접속), 1초 주기 `DATA`, 시나리오(`normal`·`storm`·`ccd-fault`), 상태 머신(`StateMachine/`), 송신 직렬화(`Net/Session`) |
| `Telescope.Simulator.Tests` | xUnit | Simulator | 상태 머신·명령 검증·`Session`·시나리오 테스트 |
| `Observatory.Core` | 라이브러리 (`net10.0`) | 없음 | 클라이언트 공통 로직: 연결(`DeviceConnection`), DATA 파서(`DataLineParser`), 명령 클라이언트(`Commands/CommandClient`, CMD·ACK 줄). UI를 모른다 |
| `Observatory.Core.Tests` | xUnit | Core | DATA·CMD·ACK 줄 테스트 (ICD 예제 줄 골든 샘플), 명령 클라이언트 테스트 (가짜 송신기·가짜 시계) |
| `Observatory.Monitor.Wpf` | WPF (`net10.0-windows`) | Core | View·ViewModel만. MVVM 기반(`ObservableObject`·`RelayCommand`)은 직접 구현 |
| `Observatory.Monitor.Probe` | 콘솔 | Core | Core 연결을 콘솔에서 확인하는 도구 |
| `Observatory.Tests` | xUnit | Simulator | 통합 테스트 자리 (M4에서 채움) |

`landsat-correction/`은 별도의 Python 실습이고 솔루션에 속하지 않는다.

참조 규칙:

- 시뮬레이터 쪽(`Telescope.Simulator*`)은 `Observatory.*` 프로젝트를 참조하지 않는다. **[빌드로 강제됨]**
- 클라이언트 쪽(`Observatory.Core`, `Observatory.Core.Tests`, `Observatory.Monitor.Wpf`, `Observatory.Monitor.Probe`)은 `Telescope.*` 프로젝트를 참조하지 않는다. 통합 테스트용 `Observatory.Tests`만 예외다. **[빌드로 강제됨]**
- `Observatory.Core`는 WPF·WinForms를 켜지 않는다. **[빌드로 강제됨]**
- 파서는 양쪽이 각자 구현한다. 규격이 맞는지는 ICD 예제 줄을 테스트에 그대로 넣어 확인한다. **[사람이 확인]**
- 의존 방향은 `Wpf → Core` 한 방향이다. Core는 이벤트(`LineReceived`, `StateChanged`)로 알리고, ViewModel이 구독한다. **[사람이 확인]**

## 3. 테스트 먼저 (Red → Green)

- **테스트 없이 구현하지 않는다.** 새 동작은 실패하는 테스트를 먼저 쓰고, 실패를 확인한 다음 구현한다. **[PR 템플릿]**
- 상태 전이 테스트는 구현 테이블에서 생성하지 않는다. ICD 표를 보고 **한 줄 = 한 케이스**로 손으로 옮긴다. **[사람이 확인]**
- 테스트 이름은 `조건_결과` 문장형이다(영어·한글 모두 있음). 테스트 프로젝트에서는 밑줄 금지(CA1707)와 메서드 PascalCase 검사를 끈다. **[분석기로 강제됨]**
- 소켓을 쓰는 테스트는 `LoopbackConnection`(포트 0)을 쓴다. 테스트마다 5초 `CancellationTokenSource`를 걸고, `Task.Delay`로 "충분히 기다리기"는 하지 않는다. **[사람이 확인]**
- 아직 구현하지 않은 동작의 테스트 자리는 `[Fact(Skip = "...")]`로 이름만 잡는다. 구현할 때 Skip을 지우고 Red부터 시작한다.

## 4. 상태 머신은 순수 함수

`Telescope.Simulator/StateMachine/`은 소켓·시간·입출력·난수와 무관하다.

- 명령: `DeviceStateMachine.Decide(DeviceSnapshot, CommandType) → CommandDecision`
- 이벤트: `DeviceStateMachine.Apply(DeviceSnapshot, DeviceEvent) → EventOutcome`
- 줄 검증: `CommandValidator.Evaluate(DeviceSnapshot, CommandRequest) → CommandDecision` (UNKNOWN_CMD → INVALID_ARG → OUT_OF_RANGE → 상태 순으로 검사한 뒤 `Decide`에 넘김)

지킬 것:

- 입력은 스냅샷(`DeviceSnapshot`) 하나와 명령 또는 이벤트 하나다. 바뀌는 상태(인스턴스 필드, 쓰기 가능한 정적 필드)를 두지 않는다. 전이 테이블은 `static readonly`로 읽기만 한다.
- 부수효과(정지, 돔 닫기, EVT 송신 등)는 실행하지 않고 `DeviceAction` 목록으로 **돌려준다**. 실행은 호출하는 쪽(`DeviceModel`, 이후 세션)이 한다.
- 전이는 테이블(`CommandTable`, `EventTable`) 한 줄로 추가한다. 같은 키가 두 번 들어가면 타입 초기화에서 바로 실패한다.
- 오류 우선순위는 FAULT > INTERLOCK > BUSY. `RESET`은 원자적이다(둘 중 하나라도 미회복이면 아무것도 해제하지 않음).

**[사람이 확인]** 이 폴더에 `System.Net`, `System.IO`, `DateTime`, `Task`, `Console`, `Random`이 들어오면 리뷰에서 막는다. (기계 검사 방법은 `docs/harness-todo.md` 참고)

## 5. 커밋과 PR

- **기능 변경과 포맷·리팩터링을 한 커밋에 섞지 않는다.** 포맷만 바꾼 커밋은 따로 만든다. **[사람이 확인]** (포맷이 빠진 커밋은 CI가 잡는다)
- 커밋 전에 셋 다 통과해야 한다. **[CI로 강제됨]**

  ```
  dotnet format ObservatoryMonitor.slnx --verify-no-changes
  dotnet build ObservatoryMonitor.slnx
  dotnet test ObservatoryMonitor.slnx
  ```

  포맷이 어긋나면 `dotnet format ObservatoryMonitor.slnx`로 고친 뒤 별도 커밋으로 남긴다.
- 커밋 메시지는 한국어 한 문장, 앞에 종류를 붙인다: `feat(sim):` `test:` `docs:` `style:` `build:` `ci:` `refactor:`. 메시지 끝에 `Co-Authored-By` 같은 트레일러를 붙이지 않는다.
- PR은 "이 PR이 하는 일"을 **한 문장**으로 쓸 수 있는 크기로 나눈다. **[PR 템플릿]**
- 앞으로 `main`에는 PR로 병합한다(지금까지는 로컬 `--no-ff` 병합). 브랜치는 작업 단위(`m2-sim`, `harness-setup` 등)로 만든다.

## 6. 코드 스타일 **[분석기로 강제됨]**

`.editorconfig`가 기준이다. 요점만 적는다.

- 파일 범위 namespace (`namespace X;`), using은 namespace 밖
- `if`/`else`/`for`/`foreach`/`while` 본문은 한 줄이어도 중괄호
- 오른쪽에서 타입이 보이면 `var` (`var client = new TcpClient();`)
- 이름: 타입·메서드·프로퍼티 PascalCase, 인스턴스 필드 `_camelCase`, 상수·`static readonly` PascalCase, 매개변수·지역 변수 camelCase, 인터페이스 `I` 접두어
- 들여쓰기 공백 4칸, 작업 트리 줄 끝 CRLF(`.gitattributes`). 파일마다 BOM 여부가 섞여 있으니 기존 파일의 BOM은 그대로 둔다.
- Nullable은 모든 프로젝트에서 켜져 있다 (`Directory.Build.props`). `!`로 경고를 숨기기 전에 null이 실제로 올 수 있는지 먼저 본다.
- 분석기는 `latest-recommended`. 남은 경고는 `docs/harness-todo.md`에 있고, 0이 되면 `TreatWarningsAsErrors`를 켠다. 새 경고를 늘리지 않는다. **[사람이 확인]**

## 7. 실행

```
dotnet run --project Telescope.Simulator -- --port 5000 --ccd-drift 0.02 --seed 42
dotnet run --project Telescope.Simulator -- --scenario storm --seed 42
dotnet run --project Observatory.Monitor.Wpf
```

클라이언트의 접속 주소는 `127.0.0.1:5000`으로 고정되어 있다.
