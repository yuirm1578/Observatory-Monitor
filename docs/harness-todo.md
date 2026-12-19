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
