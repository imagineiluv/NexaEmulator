# NexaEmulator

설비 PLC 에뮬레이터다. 이전 이름은 NexaLogic.Emulator다. 실제 설비 PLC 대신 이 프로그램을 띄우면 클라이언트의 PLC 드라이버가 여기에 붙는다(MELSEC MC 3E 바이너리).

- **태그**는 클라이언트가 쓰는 파일에서 읽는다:
  - `bin\IODRIVER\IOConfig.json`: 태그 이름(IOName)과 블록.
  - MAP XML(클라이언트 PLC 드라이버 설정): 블록의 장치 주소와 항목.
- **설비 동작**은 NexaFramework.Workflow 워크플로우로 만든다. 예를 들어 클라이언트가 요청 비트를 올리면 응답을 쓰고, ALIVE 비트를 1초마다 뒤집는다.
- **장치 목록**(어떤 PLC를 어느 포트에 띄울지)은 사람이 `emulator.yaml`에 적는다. EqInfo.txt는 읽지 않는다.
- **범위:** 설비 쪽 PLC만 흉내 낸다. MC 서버는 NexaLogic의 `NexaLogic.Plc.Simulator`를 그대로 쓴다(`lib\`).

## 빌드(Visual Studio 2019, 폐쇄망)

이 레포만 받아서 빌드한다. 하위 모듈은 없다. NexaLogic·NexaFramework는 빌드한 DLL을 `lib\`에 넣어 두었다. 출처와 해시는 [lib/README.md](lib/README.md)에 있다.

**필요한 것:**

- Visual Studio 2019 16.8 이상(2022도 된다)의 ".NET 데스크톱 개발" 워크로드. .NET Framework 4.8 Targeting Pack이 들어 있다.
- NuGet 미러에서 받을 패키지:

  | 프로젝트 | 패키지 |
  | --- | --- |
  | Core | YamlDotNet 18.1.0, System.Text.Json, Microsoft.Bcl.AsyncInterfaces, System.Collections.Immutable, System.Diagnostics.DiagnosticSource, System.Runtime.CompilerServices.Unsafe, System.Threading.Channels, System.Threading.Tasks.Dataflow, System.Threading.Tasks.Extensions(버전은 Core 프로젝트 파일) |
  | Tests | xunit 2.4.2, xunit.runner.visualstudio 2.4.5, Microsoft.NET.Test.Sdk 16.11.0 |
  | `-Vs2019Check`일 때만 | Microsoft.Net.Compilers.Toolset 3.11.0 |

**빌드하는 방법:**

- Visual Studio에서 `NexaEmulator.sln`을 열고 빌드한다. 시작 프로젝트는 `NexaEmulator.Desktop`이다.
- 또는 PowerShell에서:

  ```powershell
  .\build.ps1                # 복원, 빌드, 테스트, .\dist로 복사
  .\build.ps1 -SkipTests
  .\build.ps1 -Vs2019Check   # VS 2019 컴파일러(Roslyn 3.11)로 빌드해 C# 10 이상 문법을 잡는다
  ```

**프로젝트 규칙:** 프로젝트는 classic csproj, .NET Framework 4.8, C# 9이다. SDK 형식으로 바꾸면 VS 2019가 프로젝트를 언로드한다. 새 `.cs` 파일은 `.csproj`에 적어야 컴파일된다. `ProjectFileTests`가 빠진 파일을 잡는다.

## 실행

`dist\NexaEmulator.exe`를 실행한다. 설정 파일(`.yaml`)은 다음 순서로 찾는다.

1. 명령줄 인자.
2. 마지막으로 연 파일.
3. 실행 폴더의 `emulator.yaml`.
4. 실행 폴더의 `samples\emulator.yaml`.

화면 위의 "설정 열기…"로 다른 파일을 고를 수도 있다. 열기 창에는 `.yaml`·`.yml` 파일만 보인다(IOConfig.json이나 워크플로우 파일과 섞이지 않게).

설정 파일은 손으로 적어도 되고 "설정 편집" 화면에서 만들어도 된다.

- **장치 목록(왼쪽):** + 로 추가(다음 포트 번호, 고른 장치의 주소·IOConfig를 이어받는다), 복제, 빼기. 카드에 주소:포트와 오류·경고 수가 나온다.
- **고른 장치(오른쪽):** 이름, 사용(끄면 띄우지 않는다), 받을 주소(0.0.0.0/127.0.0.1을 고르거나 적는다), 포트, MAP 파일, IOConfig 파일, 드라이버 이름, 워크플로우 폴더.
  - 파일·폴더는 "찾아보기…"로 고른다. 설정 파일 폴더 아래에 있으면 저장할 때 상대 경로로 적는다.
  - 드라이버 이름은 IOConfig에서 읽은 이름 가운데서 고른다. IOConfig를 고를 때 이름이 하나뿐이거나 장치 이름과 같은 것이 있으면 채운다.
  - 워크플로우 폴더는 처음에 `workflows/장치이름`이고, 이름을 바꾸면 따라 바뀐다. 없으면 저장할 때 만든다.
- **검사:** 고칠 때마다 MAP·IOConfig를 실제로 읽어 블록·IO 태그·워크플로우 수를 보이고, 없는 파일, 드라이버 이름에 맞는 태그가 없는 것, 켜진 장치끼리 포트가 겹치는 것(0.0.0.0은 모든 주소와 겹친다)을 알린다. 오류가 있어도 물어보고 저장할 수 있지만 그 장치는 뜨지 않는다.
- **저장:** "저장", "다른 이름으로…", "저장하고 적용"(저장하고 이 설정으로 장치를 다시 띄운다). "새로"는 빈 설정에서 시작한다. 손으로 적은 주석(#)은 저장하면 없어지므로 먼저 묻는다.

```yaml
# emulator.yaml. 상대 경로는 이 파일이 있는 폴더 기준이다.
devices:
  - name: EQ01_PLC
    listenAddress: 0.0.0.0          # 다른 PC(클라이언트)에서 붙으려면 0.0.0.0, 이 PC 안에서만 쓰면 127.0.0.1
    port: 5000                      # 클라이언트 PLC 드라이버 설정의 포트와 같게
    mapFile: EQ01_PLC_MAP.xml       # 클라이언트가 쓰는 MAP 파일
    ioConfigFile: IOConfig.json     # 클라이언트의 bin\IODRIVER\IOConfig.json을 그대로 가리켜도 된다
    ioDriverName: EQ01_PLC          # IOConfig에서 이 드라이버 이름(indriver/outdriver.name)의 태그만 쓴다
    workflowFolder: workflows/EQ01_PLC
    enabled: true                   # false면 띄우지 않는다(적지 않으면 true)
```

- 키는 위 이름 그대로(대소문자까지) 쓴다. 모르는 키나 틀린 값이 있으면 몇 행 몇 열인지 알려 주고 띄우지 않는다.
- 경로는 따옴표 없이 적거나 작은따옴표로 감싼다. 큰따옴표 안에서는 `\`가 이스케이프 문자라 `"C:\Client\bin"`은 틀린다.
- 예전 `emulator.json`은 읽지 않는다. 위 모양으로 옮겨 적는다.

클라이언트 쪽에서는 PLC 드라이버 설정의 IP 주소와 포트를 에뮬레이터 PC로 바꾼다. 에뮬레이터는 네트워크 번호와 국번을 가리지 않고 받는다.

**화면:**

- **옆 칸:** 장치 카드(받는 중/끊음, 주소, 클라이언트 연결 수, 연결 끊기·다시 받기)와 워크플로우 카드(트리거, 마지막 실행 시각, 실행 중 번호). 통신 탭에서는 워크플로우 대신 통신 요약이 나온다.
- **워크플로우:** 가운데 캔버스에서 노드 카드를 끌어 옮기고, 오른쪽 칸의 속성·트리거·연결 탭에서 고친다.
  - 화면 옮기기: 빈 곳을 끌거나 가운데 단추로 끈다. 휠은 마우스 자리를 중심으로 확대·축소하고, Shift+휠은 옆으로 스크롤한다.
  - 아래 도구 막대: 확대·축소, 화면 맞춤, 자동 배치, 노드 추가(+). 노드 추가는 고른 노드 뒤에 붙이고 비어 있는 첫 포트로 잇는다.
  - 정지·재개: 편집기 머리의 "정지", 또는 카드의 오른쪽 단추 메뉴 → 정지. 돌고 있는 실행을 취소하고(진행 탭에 "정지했다."), 이어서 하려고 기억한 실행을 버리고, 자동 실행(시작·쓰기·간격 트리거)을 멈춘다. 카드에 "정지됨"이 붙는다. "실행"으로 한 번씩 돌릴 수는 있다. 같은 자리의 "재개"로 다시 켠다(정지한 동안 온 트리거는 실행하지 않는다). 정지는 저장해도 남고, 설정을 다시 읽거나 프로그램을 다시 열면 풀린다. 예: ALIVE 토글을 정지해 설비 응답 끊김을 흉내 낸다.
  - 워크플로우 지우기: 옆 칸 카드의 오른쪽 단추 메뉴 → 삭제, 카드를 고르고 Delete, 또는 편집기 머리의 휴지통 단추. 묻고 나서 파일을 휴지통으로 옮기고(되살릴 수 있다), 그 워크플로우의 트리거를 풀고 돌고 있던 실행을 멈춘다.
  - 연결선은 다음 노드가 오른쪽에 있으면 곡선으로, 왼쪽이나 바로 위·아래에 있으면 카드를 피해 꺾어 돌아간다.
  - 실행 중: 도는 노드는 파란 테두리, 끝난 노드는 ✓(실패는 빨강), 지나간 연결은 초록이다. 값 기다리기·기다리기 노드는 남은 시간을 막대로 보인다.
  - Delete 키로 고른 노드를 지우고, Ctrl+S로 저장한다.
- **진행:** 실행 기록. 시작, 노드 시작·끝, 결과, 쓴 값이 보인다. 간격 트리거 실행은 숨길 수 있다.
- **태그:** MAP 블록·항목의 지금 값. 값을 고치면 장치에 쓴다. 위 검색 칸으로 IOName·블록·항목·주소를 거른다. MAP·IOConfig를 읽으며 생긴 경고도 여기에 나온다.
- **통신:** 클라이언트 접속·끊김과 클라이언트가 쓴 주소·값.
  - 검색(주소, 태그, HEX), 구분 칩(전체/쓰기/연결/끊김), "내부 쓰기 포함"(워크플로우·태그 탭이 쓴 것)으로 거른다.
  - 일시정지하면 새 기록을 모아 두었다가 다시 보기를 누를 때 넣는다. 내보내기는 보이는 줄을 CSV(UTF-8)로 저장한다.
  - 줄을 고르면 아래 "패킷 상세"에 쓴 값의 HEX/ASCII와 MAP 항목별 값이 같은 색으로 나온다. 워드는 아래 바이트가 앞 글자다.
  - 통신 요약의 읽기 요청은 장치 메모리가 센 읽기 횟수(워드+비트)다. 시뮬레이터는 프레임 단위 수신·송신 수를 세지 않는다. 클라이언트 쓰기·재연결은 화면을 연 뒤에 센다.
- **설정 열기·설정 편집·다시 시작:** 오른쪽 위 단추. 다시 시작은 설정·MAP·IOConfig·워크플로우를 다시 읽는다.
- **밝게/어둡게:** 오른쪽 위 해·달 단추로 바꾼다. 고른 것은 `%LOCALAPPDATA%\NexaEmulator\theme.txt`에 남는다.

## 워크플로우

워크플로우는 장치의 `workflowFolder`에 있는 `*.workflow` 파일(NexaFramework.Workflow canonical v2 JSON) 하나에 하나씩 들어 있다. 화면에서 만들고 저장하면 된다.

**트리거** (`metadata.extensions["nexa.plcemu"].trigger`):

| on | 뜻 | 속성 |
| --- | --- | --- |
| `startup` | 장치가 시작할 때 한 번 | |
| `write` | 클라이언트가 블록에 써서 그 항목 값이 조건에 맞게 바뀔 때(거짓→참) | `tag`, `item`, `op`, `value`, `source`(`client` 기본: 클라이언트가 쓴 것만, `any`: 에뮬레이터가 쓴 것도), `whileRunning` |
| `interval` | 정한 간격마다 | `intervalMs`(50 이상) |
| `manual` | 화면에서 실행할 때만 | `whileRunning` |

**실행 순서:**

- 같은 워크플로우는 한 번에 하나만 돈다.
- 실행 중에 트리거가 또 오면 `whileRunning`에 따라 처리한다.
  - `skip`(기본): 건너뛴다. 진행 탭에 "건너뜀"이 남는다.
  - `queue`: 기억했다가 앞 실행이 끝난 뒤 한 번 더 실행한다. 진행 탭에 "예약"이 남는다.
    - 그동안 여러 번 와도 한 번으로 합친다.
    - 장치를 멈추거나 워크플로우를 다시 읽으면 기억한 것을 버린다.
    - 화면에서는 트리거의 "실행 중에 오면 끝난 뒤 이어서 실행"을 체크한다.
    - 이어서 하는 실행은 그때 값이 조건에 맞는지 다시 보지 않는다. 필요하면 워크플로우 첫 노드에 `plc.check`를 둔다.
- 간격·시작 트리거는 늘 건너뛴다.
- 서로 다른 워크플로우는 동시에 돈다. 같은 항목에 쓰면 나중에 쓴 값이 남는다.
- 한 워크플로우 안에서 한 노드가 두 갈래로 나가면 두 갈래는 동시에 돈다.

**노드:**

| typeId | 하는 일 | 속성 |
| --- | --- | --- |
| `plc.write` | 항목에 값을 쓴다. 항목을 비우면 블록 전체에 쉼표로 이은 값을 쓴다(클라이언트와 같은 모양). | `tag`, `item`, `value` |
| `plc.check` | 값을 한 번 보고 `true`/`false` 포트로 나간다. | `tag`, `item`, `op`, `value` |
| `plc.wait` | 값이 조건에 맞을 때까지 기다린다. 시간이 지나면 `timeout` 포트로 나간다. | `tag`, `item`, `op`, `value`, `timeoutMs` |
| `delay` | 정한 시간만큼 기다린다. | `ms` |
| `log` | 진행 기록에 글을 남긴다. | `message` |

- `tag`는 IOConfig의 IOName이나 MAP의 블록 이름이다.
- `op`는 `eq` `ne` `gt` `ge` `lt` `le` 중 하나다. 두 값이 모두 숫자로 읽히면 숫자로 비교하고(`12345E-2` = 123.45), 아니면 글자로 비교한다(`eq`, `ne`만 된다).
- 예제는 `samples\workflows\EQ01_PLC`에 있다: 시작 초기값, ALIVE 토글, LOT 시작 요청 응답.

## MAP 형식

```xml
<PLCDriver>
  <ItemGroupCollection>
    <ItemGroup Name="IG_EQ_STATUS">
      <Item Name="ALIVE" Offset="0:0" Points="1:1" Representation="BIT" />
      <Item Name="MODE" Offset="1" Points="1" Representation="I" />
    </ItemGroup>
  </ItemGroupCollection>
  <BlockMap>
    <Block Name="EQ_STATUS" DeviceCode="W" HeadDevice="1000" Points="4">
      <ItemGroup Name="IG_EQ_STATUS" />
    </Block>
  </BlockMap>
  <DataGathering><Scan /><OnDemand /><LinkTest /></DataGathering>
  <Transaction><Receive /><Send /></Transaction>
</PLCDriver>
```

**블록과 항목:**

- Block은 ItemGroup을 이름으로 가리킨다. 여러 개를 가리킬 수 있고, Block 안에 Item을 바로 적어도 된다. 한 블록 안에서 항목 이름은 겹치면 안 된다.
- HeadDevice는 W·B·X·Y·SB·SW면 16진, D·M·L·R·ZR이면 10진이다. D에 `1A0`을 적으면 MAP 검사 오류다.
- Offset과 Points는 10진이다.
- 워드 장치의 비트는 `Offset="워드:비트"`로 적는다. 비트 쪽도 10진이라 `0:10`은 첫 워드의 비트 10이고, `0:16`은 둘째 워드의 비트 0이다. `0.A`나 `0:A`는 틀린 표기다.
- 비트 장치(B 등)의 항목은 `Representation="BIT"`여야 한다. Points는 점 수다.

**값 모양:** 클라이언트가 드라이버에서 받는 글자와 같게 보이고 받는다.

| Representation | 워드 → 글자 | 예 |
| --- | --- | --- |
| I / SI | 정수, 1~2워드(아래 워드 먼저). Multiplier가 있으면 곱한 값 | `1170 0001` → `70000`, `007B`(×0.1) → `12.3` |
| DBL / SDBL | 2워드: `워드0.워드1`, 1워드: `아래바이트.위바이트`(SDBL은 정수 쪽만 부호) | `1170 0001` → `4464.1` |
| EXP | 워드0 가수, 워드1 지수(지수가 양수면 `E+`) | `3039 FFFE` → `12345E-2` |
| A | 워드마다 2글자, 아래 바이트가 앞 글자 | `4241 4443` → `ABCD` |
| H / B | 16진 4글자 / 2진 16글자, 뒤 워드부터 | `ABCD` → `ABCD` |
| BIT | 점마다 한 글자, 앞 점이 앞 글자 | B2A1..B2A3 = 0,1,1 → `011` |

**값을 쓸 때의 규칙:**

- DBL·SDBL의 소수 쪽은 클라이언트 PLC 드라이버처럼 뒤의 0을 떼고 정수로 읽는다. `4464.1`, `4464.10`, `4464.0001`은 모두 워드1 = 1이 된다. 소수 쪽은 4자리(1워드면 2자리)까지다.
- EXP는 `가수E지수`로 쓴다. 에뮬레이터 화면에서는 `25.5`처럼 보통 수도 받아 `255E-1`로 쓴다.

## MAP을 쓸 때의 주의점

- **워드 비트 항목은 `Points="1:1"`(여러 비트면 `"n:n"`)로 적는다.** `Points="0:1"`이면 클라이언트에서 빈 값으로 읽히고 쓰기는 오류가 난다.
  - 에뮬레이터는 `0:1`을 1비트로 다루고 태그 탭에 경고를 낸다.
  - 실제 클라이언트 MAP이 어떻게 적혀 있는지 확인이 필요하다.
- **A 항목:** 남는 자리는 NUL로 채운다. 클라이언트에서는 `LOT-0001` 뒤에 공백이 붙어 보인다. 에뮬레이터 화면과 워크플로우 비교에서는 뒤 공백을 뗀다.
- **워드 단위 BIT 항목**(`Offset="1" Points="1" Representation="BIT"`)은 읽기와 쓰기가 서로 맞지 않는다. 비트는 `워드:비트`로 적는다.
- 비트 항목은 화면에서 MELSEC 표기(`W1000.1`)로 보인다.

## 확인한 것과 남은 것

**확인했다:**

- 클라이언트 PLC 드라이버가 에뮬레이터에 접속했고, 예제 MAP 5블록을 모두 읽었다.
- 드라이버의 LOT 시작 요청 쓰기가 예제 워크플로우 응답(RESULT=1, REPLY=1, 5초 뒤 해제)으로 이어졌다.
- 값 모양은 위 표와 같다(테스트 `TagTests`, `DeviceTests`).

**남았다:**

- 실제 클라이언트의 MAP 파일과 IOConfig.json으로 확인하지 않았다(레포에는 가짜 예제만 둔다). 워드 비트 Points 형식(`0:1`이냐 `1:1`이냐)을 거기서 봐야 한다.
- 클라이언트 프로그램 전체를 붙여 보지는 않았다. 드라이버만 붙였다.
- 다중 블록 명령(0406/1406)은 에뮬레이터가 받지만, 시험에서 드라이버는 단일 블록 명령(0401/1401)만 보냈다.

## 레포 구조

| 경로 | 내용 |
| --- | --- |
| `src/NexaEmulator.Core` | 설정, MAP·IOConfig 읽기, 장치(MC 서버), 워크플로우 노드·트리거·실행 |
| `src/NexaEmulator.Desktop` | WPF 화면(`NexaEmulator.exe`) |
| `tests/NexaEmulator.Tests` | xUnit 테스트. 샘플 핸드셰이크를 MC 프레임으로 끝까지 돌리는 테스트 포함 |
| `samples` | 가짜 예제: emulator.yaml, MAP, IOConfig, 워크플로우 |
| `lib` | NexaLogic·NexaFramework DLL과 출처 |

실제 클라이언트 설정 파일과 클라이언트 PLC 드라이버·로그 DLL은 이 레포에 넣지 않는다.
