# 검증 장치(하네스) 남은 일

`Directory.Build.props`로 분석기(`AnalysisLevel=latest-recommended`)와 코드 스타일 검사를 켠 뒤 남은 경고와 할 일을 적는다.
`TreatWarningsAsErrors`는 아래 경고가 0이 되면 켠다.

## 남은 경고 (1개)

| 프로젝트 | 위치 | 규칙 | 내용 | 고치지 않은 이유 |
| --- | --- | --- | --- | --- |
| Observatory.Monitor.Wpf | `ViewModels/MainViewModel.cs:8` | CA1001 | `MainViewModel`이 `CancellationTokenSource _cts`를 필드로 가지지만 `IDisposable`이 아니다 | 고치려면 `IDisposable`을 구현하고 창이 닫힐 때 `Dispose`를 부르는 흐름을 새로 만들어야 한다. 종료 동작이 바뀌므로 직접 결정한다 |

고치는 방법 후보:
- `MainViewModel : IDisposable`로 바꾸고 `Dispose()`에서 `_cts?.Cancel()`과 `_cts?.Dispose()`를 부른다. `MainWindow`가 닫힐 때(`Closed`) 호출한다. 지금 있는 `Shutdown()`과 역할이 겹치니 하나로 합칠지 정한다.
- 또는 `_cts`는 `Connect()` 안에서 만들고 `finally`에서 이미 `Dispose`하므로, 필드로 들고 있는 이유(취소용)가 남는지 보고 설계를 정한다.

이 경고를 고치면 `Directory.Build.props`에 `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`를 넣는다.

## 경고를 고치며 동작은 그대로 둔 곳

| 위치 | 바꾼 것 | 동작 |
| --- | --- | --- |
| `Observatory.Core/Protocol/DataLineParser.cs` | `TryParse`의 `sample`에 `[NotNullWhen(true)]` | 표기만 추가. 컴파일러가 "성공하면 `sample`은 null이 아님"을 검사한다 |
| 같은 파일 | `Equals("DATA")` 등 3곳에 `StringComparison.Ordinal` | `string.Equals(string)`은 원래 서수 비교라 결과가 같다 |
| `Observatory.Core/Connection/ConnectionState.cs` | `GetField(...)!`, `DescriptionAttribute?` | 표기만 바꿈 |
| `Observatory.Monitor.Wpf/ViewModels/MainViewModel.cs` | `sealed class`, `out TelemetrySample?` | 상속하는 곳이 없어 동작이 같다 |

## 동작에 영향이 있어 고치지 않은 것

- `EnumExtensions.GetDescription`(`ConnectionState.cs`): enum에 정의되지 않은 값(예: `(ConnectionState)99`)을 넘기면 `GetField`가 null을 돌려주고 `GetCustomAttribute`에서 `ArgumentNullException`이 난다. 지금은 이 메서드를 부르는 곳이 없다. null이면 `value.ToString()`을 돌려주게 바꿀지는 직접 정한다.

## 분석기 설정으로 정한 것

- 테스트 프로젝트(이름이 `.Tests`로 끝나는 프로젝트)에서는 CA1707(이름에 밑줄 금지)을 끈다. 테스트 이름은 `조건_결과` 형태로 짓기 때문이다. 이 규칙 때문에 나던 경고 78개가 사라졌고, 프로덕션 코드에는 그대로 적용된다.

## 기계 검사로 옮기지 못한 규칙 (AGENTS.md에서 [사람이 확인])

- **상태 머신 순수성:** `Telescope.Simulator/StateMachine/`에 `System.Net`·`System.IO`·`DateTime`·`Task`·`Console`·`Random`이 들어오지 않게 하는 검사. 분석기 금지 목록(BannedApiAnalyzers)은 프로젝트 단위로만 걸리는데, 같은 프로젝트의 `Program.cs`·`Net/Session.cs`가 소켓을 쓴다. `StateMachine/`을 별도 프로젝트(참조 없음)로 떼면 2장의 참조 검사처럼 빌드로 막을 수 있다. 구조 변경이라 직접 정한다.
- **기능·포맷 커밋 분리:** CI는 "포맷이 안 맞는 커밋"은 잡지만 "포맷과 기능이 섞인 커밋"은 구분하지 못한다.
- **커밋 전 검사:** 지금은 push 후 CI에서 확인한다. 커밋 전에 막으려면 git pre-commit 훅(`dotnet format --verify-no-changes`)을 각자 설치해야 한다(`core.hooksPath` 설정이 필요해 리포에 넣지 않았다).
