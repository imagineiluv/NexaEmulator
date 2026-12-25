<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/readme/hero-dark.svg">
  <img src="docs/images/readme/hero-light.svg" alt="NexaOps.Simulator. 설비가 없을 때 PLC와 SECS 장비 자리에 대신 띄워 두고 프로그램을 시험하는 도구" width="100%">
</picture>

# NexaOps.Simulator

설비나 상위 시스템이 없을 때 그 자리에 대신 띄워 두고 통신 프로그램을 시험하는 Windows 도구입니다. 설비 제어나 보고 프로그램을 만드는 개발자가 자기 PC나 CI에서 쓸 수 있습니다. 서로 다른 두 프로그램이 들어 있습니다.

- **NexaEmulator**는 설비 PLC를 대신합니다. MELSEC MC 3E, 4E로 붙은 프로그램에 PLC 메모리를 보여 주고, 워크플로우로 만든 설비 동작대로 답합니다.
- **NexaSimulator**는 SECS 장비나 호스트를 대신합니다. HSMS로 메시지를 주고받고, 정의와 맞는지 비교합니다.

> [!IMPORTANT]
> 시험은 이 저장소의 예제와 시험용 클라이언트로 했습니다. 현장에서 쓰는 상위 프로그램 전체, 업체의 SECS 드라이버와 로그로는 아직 확인하지 않았습니다.

[화면](#화면) · [시작하기](#시작하기) · [PLC 장치 하나 띄우기](#plc-장치-하나-띄우기) · [구조](#구조) · [지금 되는 것](#지금-되는-것) · [사용 설명서](#사용-설명서)

## 화면

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/readme/screen-secs-dark.png">
  <img src="docs/images/readme/screen-secs-light.png" alt="NexaSimulator 화면. 왼쪽은 메시지 정의 목록, 가운데는 고른 S6F11의 본문, 아래는 주고받은 메시지와 정의 비교 결과" width="100%">
</picture>

**NexaSimulator**에서 메시지를 골라 보내고, 주고받은 메시지가 정의와 맞는지 봅니다.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/readme/screen-log-dark.png">
  <img src="docs/images/readme/screen-log-light.png" alt="로그 뷰어. SECS 로그를 메시지 단위로 나누어 방향, 정의와 다른 점, 응답 시간을 보여 준다" width="100%">
</picture>

**로그 뷰어**에서 SECS 로그를 메시지 단위로 읽고, 요청과 응답을 짝지어 걸린 시간을 봅니다.

<sub>지어낸 예제로 같은 PC 안에서 찍은 화면입니다. 그 뒤로 창의 머리 줄과 연결 칸의 배치가 조금 달라졌습니다.</sub>

## 시작하기

Windows와 .NET Framework 4.8이 필요합니다. 빌드에는 Visual Studio 2019 16.8 이상의 `.NET 데스크톱 개발` 워크로드를 씁니다. 2022로도 빌드됩니다.

```powershell
git clone https://github.com/imagineiluv/NexaOps.Simulator.git
cd NexaOps.Simulator
.\build.ps1
```

빌드와 시험이 끝나면 `dist` 폴더에 실행 파일이 생깁니다.

```powershell
.\dist\NexaEmulator.exe samples\emulator.yaml    # PLC 에뮬레이터를 예제로 띄운다
.\tools\Start-SecsPair.ps1                       # SECS 장비 창과 호스트 창을 띄워 서로 붙인다
```

빌드하지 않고 써 보려면 [릴리스](https://github.com/imagineiluv/NexaOps.Simulator/releases)의 ZIP을 받습니다. 0.4.1까지는 두 프로그램을 나누기 전이라 SECS 시뮬레이터를 `NexaEmulator.exe --secs`로 엽니다.

폐쇄망 PC에서 빌드하는 방법과 NuGet 패키지 목록은 [빌드](#빌드visual-studio-2019-폐쇄망)에 있습니다.

## PLC 장치 하나 띄우기

어떤 PLC를 어느 포트에 띄울지 YAML 파일에 적습니다. 태그는 시험할 프로그램이 쓰는 MAP 파일에서 읽습니다.

```yaml
devices:
  - name: EQ01_PLC
    listenAddress: 127.0.0.1
    port: 5000
    mapFile: EQ01_PLC_MAP.xml
    workflowFolder: workflows/EQ01_PLC
```

창 없이 띄우고, 정해 둔 순서대로 주고받는지 시험할 수도 있습니다. 통과하면 종료 코드가 0입니다.

```powershell
cd dist
.\NexaEmulator.Console.exe samples\emulator.yaml --check
.\NexaEmulator.Console.exe samples\emulator.yaml --expect samples\emulator.expect.yaml --report out\expect.xml
```

시험할 프로그램에서는 PLC 주소와 포트만 이 PC로 바꿉니다.

## 구조

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/readme/structure-dark.svg">
  <img src="docs/images/readme/structure-light.svg" alt="구성도. 시험할 프로그램이 MC 3E, 4E로 NexaEmulator에, HSMS로 NexaSimulator에 붙는다. 제품마다 화면과 콘솔 실행 파일이 있고, 스크립트와 CI는 콘솔 실행 파일을 쓴다" width="100%">
</picture>

두 프로그램은 실행 파일, 설정 파일, 사용자 폴더가 따로이고 화면 부품과 결과 파일 코드만 같이 씁니다. 폴더마다 맡는 일은 [레포 구조](#레포-구조)에 있습니다.

## 지금 되는 것

| 기능 | 되는 것 | 아직 안 되는 것 |
|---|---|---|
| PLC 대신하기 | MC 3E, 4E의 바이너리와 ASCII, 여러 장치를 포트마다 띄우기 | MELSEC MC가 아닌 PLC 통신 |
| 설비 동작 | 화면에서 워크플로우 그리기. 시작, 쓰기, 간격으로 실행하고 조건과 반복 쓰기 | 워크플로우에서 SECS 메시지 보내기 |
| SECS 메시지 | 장비와 호스트, Active와 Passive, 메시지 정의 편집, 자동 응답 | GEM 상태 모델 같은 절차, SECS-I(RS-232), 한 창에서 여러 연결 |
| 통신 이상 | 응답 지연, 오류 응답, 무응답, 연결 끊기 | SECS의 틀린 응답과 Select 안 함은 화면에서만 됩니다 |
| 로그 | SECS 로그 읽기와 정의 비교, 로그로 메시지 정의 만들기, PLC 통신 기록 재생 | 바이트 덤프만 있거나 본문이 XML인 SECS 로그 |
| 자동 시험 | 기대 시험과 JUnit, TRX 결과, HTTP 원격 제어 | NexaSimulator의 Windows 서비스와 MCP 서버 |

확인한 방법과 남은 일은 [확인한 것과 남은 것](#확인한-것과-남은-것)에 적어 두었습니다.

## 사용 설명서

| 찾는 것 | 제목 |
|---|---|
| 필요한 패키지, 빌드, 버전, 릴리스 | [빌드](#빌드visual-studio-2019-폐쇄망) |
| NexaEmulator 실행과 화면 | [PLC 에뮬레이터](#plc-에뮬레이터) |
| NexaEmulator를 창 없이 쓰기 | [콘솔 모드](#창-없이-띄우기콘솔-모드), [Windows 서비스](#windows-서비스로-두기), [기대 시험](#기대-시험--expect), [원격 제어](#원격-제어http-json) |
| 설비 동작 만들기 | [워크플로우](#워크플로우), [예제](#예제), [MAP 형식](#map-형식) |
| PLC 응답 지연, 오류, 끊김 흉내 | [통신 이상 흉내](#통신-이상-흉내) |
| NexaSimulator 실행과 화면 | [SECS 시뮬레이터](#secs-시뮬레이터) |
| 메시지 정의와 로그 | [SMD](#smd메시지-정의), [로그 뷰어](#로그-뷰어), [로그로 보내기](#로그로-보내기), [로그로 SMD 만들기](#로그로-smd-만들기) |
| NexaSimulator를 창 없이 쓰기 | [simulator.yaml](#창-없이-띄우기simulatoryaml) |

이 저장소의 이전 이름은 NexaEmulator다(그전에는 NexaLogic.Emulator).

이 문서에서 **클라이언트**는 시험할 대상이다: 설비 PLC에 MC 프로토콜로 붙거나, 장비·호스트와 HSMS로 SECS 메시지를 주고받는 상위 프로그램(설비 제어·보고 프로그램).

| 테스터 | 대신하는 것 | 통신 | 실행 파일 |
| --- | --- | --- | --- |
| [PLC 에뮬레이터](#plc-에뮬레이터)(NexaEmulator) | 설비 PLC | MELSEC MC 3E·4E(바이너리·ASCII) | `NexaEmulator.exe`. 창 없이는 `NexaEmulator.Console.exe` |
| [SECS 시뮬레이터](#secs-시뮬레이터)(NexaSimulator) | 장비 또는 호스트 | HSMS(SECS-II 메시지) | `NexaSimulator.exe`. 창 없이는 `NexaSimulator.Console.exe` |
| 시험용 MC 클라이언트 | 클라이언트(PLC에 붙는 쪽) | MC 3E·4E | `tools\MCProtocolTestSet`(받아 온 실행 파일) |
| 시험용 SECS 호스트 | 호스트 또는 장비(NexaSimulator의 상대) | HSMS | `tools\QoderSecs`(받아 온 실행 파일, .NET 8 필요) |

- 두 테스터는 서로 다른 제품이다. 프로젝트, 실행 파일, 설정 파일, 사용자 폴더가 따로이고 서로를 모른다. 둘이 같이 쓰는 코드(화면 부품과 색, 기대 시험 결과 파일, 원격 제어의 HTTP 서버)는 `NexaOps.Common`과 `NexaOps.Common.Wpf`에 있다.
- 배포물은 `dist` 폴더 하나다. 두 제품의 실행 파일이 같이 들어 있고, 같이 쓰는 DLL은 한 벌이다. 버전도 같이 올린다.
- 솔루션은 `NexaOps.Simulator.sln` 하나다. 0.4.x까지는 SECS 시뮬레이터가 `NexaEmulator.exe` 안의 창이었다(`--secs`). 그때의 창 배치와 로그 형식 파일은 `NexaSimulator.exe`를 처음 띄울 때 읽어 온다.
- 테스터를 더하면 이 표에 줄을 더하고, 아래에 그 테스터의 절을 둔다.

## 빌드(Visual Studio 2019, 폐쇄망)

이 레포만 받아서 빌드한다. 하위 모듈은 없다. NexaLogic·NexaFramework·NexaGEM은 빌드한 DLL을 `lib\`에 넣어 두었다. 출처와 해시는 [lib/README.md](lib/README.md)에 있다.

**필요한 것:**

- Visual Studio 2019 16.8 이상(2022도 된다)의 ".NET 데스크톱 개발" 워크로드. .NET Framework 4.8 Targeting Pack이 들어 있다.
- NuGet 미러에서 받을 패키지:

  | 프로젝트 | 패키지 |
  | --- | --- |
  | NexaEmulator.Core | YamlDotNet 18.1.2, System.Text.Json, Microsoft.Bcl.AsyncInterfaces, System.Collections.Immutable, System.Diagnostics.DiagnosticSource, System.Runtime.CompilerServices.Unsafe, System.Threading.Channels, System.Threading.Tasks.Dataflow, System.Threading.Tasks.Extensions(버전은 프로젝트 파일) |
  | NexaSimulator.Core | 위에서 System.Collections.Immutable과 System.Threading.Tasks.Dataflow를 빼고, Microsoft.Extensions.Options와 Microsoft.Extensions.Logging.Abstractions를 더한 것(Microsoft.Extensions.DependencyInjection.Abstractions와 Microsoft.Extensions.Primitives가 함께 온다). 같은 패키지는 두 제품이 같은 버전을 쓴다 |
  | NexaOps.Common | YamlDotNet, System.Text.Json |
  | 시험 프로젝트 둘 | xunit 2.4.2, xunit.runner.visualstudio 2.4.5, Microsoft.NET.Test.Sdk 16.11.0 |
  | `-Vs2019Check`일 때만 | Microsoft.Net.Compilers.Toolset 3.11.0 |

**빌드하는 방법:**

- Visual Studio에서 `NexaOps.Simulator.sln`을 열고 빌드한다. 시작 프로젝트는 `NexaEmulator.Desktop`(PLC 에뮬레이터) 또는 `NexaSimulator.Desktop`(SECS 시뮬레이터)이다.
- 또는 PowerShell에서:

  ```powershell
  .\build.ps1                # 복원, 빌드, 테스트, .\dist로 복사
  .\build.ps1 -SkipTests
  .\build.ps1 -Vs2019Check   # VS 2019 컴파일러(Roslyn 3.11)로 빌드해 C# 10 이상 문법을 잡는다
  .\build.ps1 -Locked        # 잠금 파일(packages.lock.json)과 다른 패키지 버전을 받지 않는다
  ```

**패키지 잠금:** 프로젝트마다 `packages.lock.json`에 패키지 버전과 내용 해시가 있다. 미러의 패키지 내용이 다르면 복원이 멈춘다(NU1403). 패키지를 바꾸면 Visual Studio에서 한 번 복원하거나 `.\build.ps1`을 돌려 잠금 파일을 새로 만들고 함께 커밋한다. `-Vs2019Check`는 컴파일러 패키지가 더해져 잠금 파일이 달라지므로 `obj\` 아래의 잠금 파일을 쓴다.

**CI:** GitHub Actions(`.github/workflows/build.yml`)가 push와 PR마다 Windows에서 `.\build.ps1 -Locked`(빌드와 시험)와 `.\build.ps1 -Vs2019Check -SkipTests`를 돈다. null 경고(CS86xx)는 오류다.

**버전:** 제품 버전은 `Directory.Build.props`의 `NexaVersion`(주.부.고침) 한 곳에 적는다. 빌드가 git 커밋 7자리를 붙여 어셈블리 정보에 넣는다(`0.1.0+abc1234`, 커밋 안 한 변경이 있으면 `+abc1234.dirty`). git이 PATH에 없으면 `.git\HEAD`와 가지 파일을 읽고, 그것도 없으면(압축 파일로 받은 소스) 버전만 넣는다. 화면은 제목 줄과 머리의 NexaEmulator 옆에, 콘솔 모드는 `--version`과 시작 줄에, 기록 파일은 열 때 run 파일에 `0.1.0 (abc1234)`처럼 보인다.

**릴리스:** `NexaVersion`을 올려 커밋한 뒤 같은 이름의 태그(`v0.1.0`)를 올리면 `.github/workflows/release.yml`이 빌드·시험하고 `dist`를 압축해 GitHub 릴리스(`NexaOps.Simulator-v0.1.0.zip`, 0.4.1까지는 `NexaEmulator-v0.4.1.zip`)를 만든다. 태그와 `NexaVersion`이 다르거나 두 제품의 빌드 버전이 태그·커밋과 맞지 않으면 멈춘다.

**프로젝트 규칙:** 프로젝트는 classic csproj, .NET Framework 4.8, C# 9이다. SDK 형식으로 바꾸면 VS 2019가 프로젝트를 언로드한다. 새 `.cs` 파일은 `.csproj`에 적어야 컴파일된다. `ProjectFileTests`가 빠진 파일을 잡는다.

## PLC 에뮬레이터

실제 설비 PLC 대신 띄우면 클라이언트의 PLC 드라이버가 여기에 붙는다(MELSEC MC 3E·4E, 바이너리·ASCII). 에뮬레이터는 설비 PLC 쪽(서버)만 맡는다.

- **태그**는 클라이언트 PLC 드라이버가 쓰는 MAP XML에서 읽는다. 블록 이름·장치 주소·항목이 모두 여기에 있고, 워크플로우는 블록 이름과 항목 이름으로 값을 읽고 쓴다. 클라이언트의 IOConfig.json은 없어도 된다([IOConfig](#ioconfig선택)).
- **설비 동작**은 NexaFramework.Workflow 워크플로우로 만든다. 예를 들어 클라이언트가 요청 비트를 올리면 응답을 쓰고, ALIVE 비트를 1초마다 뒤집는다.
- **장치 목록**(어떤 PLC를 어느 포트에 띄울지)은 사람이 `emulator.yaml`에 적는다. EqInfo.txt는 읽지 않는다.
- **범위:** 설비 쪽 PLC만 흉내 낸다. MC 서버는 NexaLogic의 `NexaLogic.Plc.Simulator`를 그대로 쓴다(`lib\`). 그 앞에 [통신 이상](#통신-이상-흉내)을 넣는 중계를 둔다.

### 실행

`dist\NexaEmulator.exe`를 실행한다. 설정 파일(`.yaml`)은 다음 순서로 찾는다.

1. 명령줄 인자.
2. 마지막으로 연 파일.
3. 실행 폴더의 `emulator.yaml`.
4. 실행 폴더의 `samples\emulator.yaml`.

화면 위의 "설정 열기…"로 다른 파일을 고를 수도 있다. 열기 창에는 `.yaml`·`.yml` 파일만 보인다(IOConfig.json이나 워크플로우 파일과 섞이지 않게).

설정 파일은 손으로 적어도 되고 "설정 편집" 화면에서 만들어도 된다.

- **장치 목록(왼쪽):** + 로 추가(다음 포트 번호, 고른 장치의 주소를 이어받는다), 복제, 빼기. 장치마다 주소:포트와 상태(정상, 경고 수, 오류 수, 꺼짐)가 나온다.
- **고른 장치(오른쪽):** 이름, 사용(끄면 띄우지 않는다), 받을 주소(0.0.0.0/127.0.0.1을 고르거나 적는다), 포트, MAP 파일, 메모리 상태 파일, 워크플로우 폴더. IOConfig는 접힌 "IOConfig 쓰기 (선택)"에 있다.
  - 파일·폴더는 "찾아보기…"로 고른다. 설정 파일 폴더 아래에 있으면 저장할 때 상대 경로로 적는다.
  - 워크플로우 폴더는 처음에 `workflows/장치이름`이고, 이름을 바꾸면 따라 바뀐다. 없으면 저장할 때 만든다.
  - "메모리 상태 (선택)"(`snapshotFile`)는 태그 탭에서 저장한 블록 값을 띄울 때 되살린다. 아래 태그 탭 설명을 본다.
- **검사:** 고칠 때마다 MAP(적었으면 IOConfig도)을 실제로 읽어 블록·IO 태그·워크플로우 수를 보이고, 없는 파일, 드라이버 이름에 맞는 태그가 없는 것, 켜진 장치끼리 포트가 겹치는 것(0.0.0.0은 모든 주소와 겹친다)을 알린다. 오류가 있어도 물어보고 저장할 수 있지만 그 장치는 뜨지 않는다.
- **저장:** "저장", "다른 이름으로…", "저장하고 적용"(저장하고 이 설정으로 장치를 다시 띄운다). "새로"는 빈 설정에서 시작한다. 손으로 적은 주석(#)은 저장하면 없어지므로 먼저 묻는다.

```yaml
# emulator.yaml. 상대 경로는 이 파일이 있는 폴더 기준이다.
devices:
  - name: EQ01_PLC
    listenAddress: 0.0.0.0          # 다른 PC(클라이언트)에서 붙으려면 0.0.0.0, 이 PC 안에서만 쓰면 127.0.0.1
    port: 5000                      # 클라이언트 PLC 드라이버 설정의 포트와 같게
    mapFile: EQ01_PLC_MAP.xml       # 클라이언트가 쓰는 MAP 파일
    workflowFolder: workflows/EQ01_PLC
    enabled: true                   # false면 띄우지 않는다(적지 않으면 true)
    # snapshotFile: states/alarm.memory.json   # 띄울 때 불러올 메모리 상태(태그 탭 "상태 저장…"으로 만든다)
logs:                               # 생략하면 %LOCALAPPDATA%\NexaEmulator\logs에 14일치
  folder: logs                      # 기록 파일 폴더
  keepDays: 14                      # 이보다 오래된 날짜 파일은 지운다. 0이면 지우지 않는다
  intervalRuns: false               # true면 간격 트리거 워크플로우의 진행도 모두 남긴다
  reads: false                      # true면 클라이언트 읽기도 남긴다(요청 블록마다 한 줄)
remote:                             # 생략하면 원격 제어를 켜지 않는다(아래 "원격 제어")
  port: 8790                        # 127.0.0.1에서만 받는다. 0이면 빈 포트
  # token: 16자-이상의-긴-글자      # 정하면 모든 요청에 토큰이 있어야 한다. 없으면 인증 없음
  enabled: true
```

- 키는 위 이름 그대로(대소문자까지) 쓴다. 모르는 키나 틀린 값이 있으면 몇 행 몇 열인지 알려 주고 띄우지 않는다.
- 경로는 따옴표 없이 적거나 작은따옴표로 감싼다. 큰따옴표 안에서는 `\`가 이스케이프 문자라 `"C:\Client\bin"`은 틀린다.
- 예전 `emulator.json`은 읽지 않는다. 위 모양으로 옮겨 적는다.

#### IOConfig(선택)

MAP만으로 모두 돌아간다. 워크플로우에서 블록 이름 대신 클라이언트의 IOName을 쓰고 싶을 때만 장치에 IOConfig.json을 적는다. 예제는 `samples\emulator-ioconfig.yaml`이다.

```yaml
    ioConfigFile: IOConfig.json     # 클라이언트의 IOConfig.json을 그대로 가리켜도 된다
    ioDriverName: EQ01_PLC          # IOConfig에서 이 드라이버 이름(indriver/outdriver.name)의 태그만 쓴다
    writeInitValues: false          # true면 띄울 때 IOConfig의 initValue를 쓴다
```

- 두면 태그 탭과 값 기록에 IOName 열이 나오고, 태그 칸·검색·기대 시험·원격 제어에서 IOName도 쓸 수 있다. 블록 이름은 그대로 쓸 수 있다.
- 드라이버 이름은 IOConfig에서 읽은 이름 가운데서 고른다. IOConfig를 고를 때 이름이 하나뿐이거나 장치 이름과 같은 것이 있으면 채운다.
- IOName으로 적은 워크플로우를 블록 이름으로 옮기려면 워크플로우 목록의 "⋯" → "IOName을 블록 이름으로 바꾸기…"를 쓴다. 고른 장치의 워크플로우 모두와 설정 파일 옆의 `*.expect.yaml`에서 태그 칸, 조건, 목록, 값의 자리표시까지 바꾼다. 칸마다 지금 글과 바꾼 글을 먼저 보여 주고, 바꾸기 전 파일은 `%LOCALAPPDATA%\NexaEmulator\backup`에 남긴다. 그 뒤에는 설정에서 IOConfig를 빼도 된다.
- IOConfig의 초기값도 옮기려면 태그 탭 "목록 ▾" → "IOConfig 초기값을 상태 파일로 내보내기…"로 `*.memory.json`을 만들고, 그 파일을 장치 설정의 "메모리 상태"(`snapshotFile`)로 고른다. 초기값이 있는 블록과 항목만 담기고, 띄울 때 같은 값을 쓴다.
- "IOConfig 초기값 쓰기"(`writeInitValues`)를 켜면 띄울 때 IOConfig의 `initValue`를 블록에 쓴다. 클라이언트가 붙기 전, startup 워크플로우보다 먼저 쓴다. 값은 항목 값을 쉼표로 이은 것(예: `0,,0`)이고, 값이 항목보다 적으면 남은 항목은 그대로 둔다. 비어 있으면 쓰지 않는다. 틀린 값은 건너뛰고 설정 검사와 태그 탭에 알린다.

클라이언트 쪽에서는 PLC 드라이버 설정의 IP 주소와 포트를 에뮬레이터 PC로 바꾼다. 에뮬레이터는 네트워크 번호와 국번을 가리지 않고 받는다.

**화면:**

- **옆 칸:** 장치 카드(받는 중/끊음, 주소, 클라이언트 연결 수, 연결 끊기·다시 받기)와 워크플로우 카드(트리거, 마지막 실행 시각, 실행 중 번호). 통신 탭에서는 워크플로우 대신 통신 요약이 나온다.
  - 상태는 색과 모양으로 같이 보인다. 장치: ✓ 받는 중, ⏸ 끊음, ✕ 시작 못함. 워크플로우: ○ 아직 안 돎, ▶ 실행 중, ✓ 성공, ✕ 실패, ! 경고(주황)·오류(빨강), ⏸ 정지됨. 마우스를 올리면 글로 나온다.
  - 워크플로우 찾기: 목록 위 칸에 치면 이름, 파일 이름, 트리거, 노드가 쓰는 태그·항목이 맞는 것만 보인다. 낱말을 띄어 쓰면 모두 맞는 것만 남는다(`응답 recipe`). 오른쪽에 맞는 수가 나오고, Esc로 지운다. 카드가 안 보여도 트리거와 실행은 그대로 돈다.
- **워크플로우:** 가운데 캔버스에서 노드 카드를 끌어 옮기고, 오른쪽 칸의 속성·트리거·연결 탭에서 고친다.
  - 화면 옮기기: 빈 곳을 끌거나 가운데 단추로 끈다. 휠은 마우스 자리를 중심으로 확대·축소하고, Shift+휠은 옆으로 스크롤한다.
  - 아래 도구 막대: 확대·축소, 화면 맞춤, 자동 배치, 노드 추가(+). 노드 추가는 고른 노드 뒤에 붙이고 비어 있는 첫 포트로 잇는다.
  - 정지·재개: 편집기 머리의 "정지", 또는 카드의 오른쪽 단추 메뉴 → 정지. 돌고 있는 실행을 취소하고(진행 탭에 "정지했다."), 이어서 하려고 기억한 실행을 버리고, 자동 실행(시작·쓰기·간격 트리거)을 멈춘다. 카드에 "정지됨"이 붙는다. "실행"으로 한 번씩 돌릴 수는 있다. 같은 자리의 "재개"로 다시 켠다(정지한 동안 온 트리거는 실행하지 않는다). 정지는 저장해도 남고, 설정을 다시 읽거나 프로그램을 다시 열면 풀린다. 예: ALIVE 토글을 정지해 설비 응답 끊김을 흉내 낸다.
  - 없는 이름 고치기: MAP이 바뀌어 블록·항목 이름이 없어졌으면 워크플로우 목록의 "⋯" → "MAP에 없는 이름 고치기…"를 쓴다. 고른 장치의 워크플로우와 설정 파일 옆의 `*.expect.yaml`에서 없는 이름을 모아 비슷한 이름과 함께 보여 준다. 대신 쓸 이름을 고른 것만 모든 파일에서 바꾸고, 바꾸기 전 파일은 `%LOCALAPPDATA%\NexaEmulator\backup`에 남긴다.
  - 번호 바꿔 복제: 옆 칸 카드의 오른쪽 단추 메뉴 → "번호 바꿔 복제…". 01 → 02처럼 적으면 이름, id, 파일 이름, 설명, 블록 이름의 번호를 바꾼 사본을 만든다. 바뀐 칸과 MAP에 없는 이름을 먼저 보여 준다. 값이나 기록 글의 번호는 바꾸지 않고 알려 준다. 포트마다 파일을 따로 두지 않으려면 트리거 태그에 변수를 쓴다(아래 포트 예제).
  - 워크플로우 지우기: 옆 칸 카드의 오른쪽 단추 메뉴 → 삭제, 카드를 고르고 Delete, 또는 편집기 머리의 휴지통 단추. 묻고 나서 파일을 휴지통으로 옮기고(되살릴 수 있다), 그 워크플로우의 트리거를 풀고 돌고 있던 실행을 멈춘다.
  - 연결선은 다음 노드가 오른쪽에 있으면 곡선으로, 왼쪽이나 바로 위·아래에 있으면 카드를 피해 꺾어 돌아간다.
  - 실행 중: 도는 노드는 파란 테두리, 끝난 노드는 ✓(실패는 빨강), 지나간 연결은 초록이다. 값 기다리기·기다리기 노드는 남은 시간을 막대로 보인다.
  - Delete 키로 고른 노드를 지우고, Ctrl+S로 저장한다.
  - 되돌리기 Ctrl+Z, 다시 하기 Ctrl+Y(또는 Ctrl+Shift+Z). 아래 도구 막대의 화살표 단추와 캔버스 오른쪽 단추 메뉴에도 있다. 노드 추가·삭제·이동, 연결, 속성, 트리거, 이름 바꾸기를 모두 되돌린다(이름 칸에 친 글자는 한 단계로 합친다). 워크플로우를 다시 열면 기록이 비워진다. 되돌려서 저장한 내용과 같아지면 "저장 안 함"이 사라진다.
  - 노드 복사 Ctrl+C, 붙여넣기 Ctrl+V, 복제 Ctrl+D. 형식·속성·표시 이름을 복사하고 연결은 따라오지 않는다. 다른 워크플로우에도 붙인다(프로그램 안에서만).
  - 글 칸 안에서는 Ctrl+Z·C·V가 그 칸의 글에 쓰인다.
  - 다른 편집기로 `*.workflow`를 고치거나 폴더에 파일을 넣고 빼면 잠깐(0.4초) 뒤 다시 읽는다. 진행 탭에 "다시 읽음"이 남는다. 밖에서 지운 워크플로우는 화면의 삭제처럼 돌던 실행과 이어서 실행하려던 트리거를 취소하고 진행 탭에 "지움"을 남긴다. 열어 둔 워크플로우는 고친 것이 없으면 파일 내용으로 다시 열고, 고친 것이 있으면 그대로 두고 상태 줄에 알린다(저장하면 덮어쓰고, ↻ 다시 읽기를 누르면 파일 내용으로 바뀐다). 장치를 띄울 때 폴더가 없었으면 보지 않는다.
- **진행:** 실행 기록. 시작, 노드 시작·끝, 결과(성공·실패, 조건 맞음, 시간 초과 등), 쓴 값이 보인다. 기록 파일과 원격 제어에는 `Succeeded`, `matched` 같은 원래 이름으로 남는다. 간격 트리거 실행은 숨길 수 있다.
- **태그:** MAP 블록·항목의 지금 값. 값을 고치면 장치에 쓴다. 위 검색 칸으로 블록·항목·주소를 거른다. MAP을 읽으며 생긴 경고도 여기에 나온다.
  - 값 기록: 표 왼쪽 핀을 눌러 항목을 고정하면, 그 값이 바뀔 때마다 아래 "값 기록"에 시각, 장치, 항목, IOName, 이전 값, 새 값, 쓴 쪽(클라이언트/에뮬레이터)이 한 줄씩 남는다(새 줄이 위, 최근 2,000줄). 같은 값을 다시 쓴 것은 남기지 않는다. 고정은 다시 시작해도 같은 이름의 장치에 남고, 프로그램을 닫으면 풀린다. 표 사이 경계를 끌어 높이를 바꾸고, "내보내기"로 CSV(UTF-8) 저장한다. 예: REQ·REPLY를 고정해 두고 핸드셰이크 순서를 본다.
  - 메모리 상태: "상태 저장…"은 지금 블록 값을 모두 `*.memory.json`으로 저장하고, "상태 불러오기…"는 그 값을 장치에 쓴다(에뮬레이터 쪽 쓰기, 블록마다 한 번). 알람 중, 가동 중 같은 상태를 만들어 두고 되살릴 때 쓴다. 시작 값 파일로 손수 적을 때는 쓸 블록과 항목만 적어도 된다: `{ "blocks": [ { "name": "EQ_STATUS", "items": { "MODE": "1" } } ] }`. 설정 화면의 "메모리 상태"(`snapshotFile`)에 고르면 띄울 때 IOConfig 초기값 다음에, 클라이언트를 받기 전에 쓴다.
  - 파일은 UTF-8 JSON이다. 블록마다 원본 값(워드 장치는 `words`에 4자리 16진 워드, 비트 장치는 `bits`에 점마다 0/1)과 읽기 쉬운 항목 값(`items`)이 있다. 불러올 때는 원본 값을 그대로 쓰고, 원본 값이 없으면 항목 값을 쓴다(적지 않은 항목은 그대로 둔다). 손으로 적을 때는 `{ "blocks": [ { "name": "EQ_STATUS", "items": { "RUN": "1", "ALARM_CODE": "77" } } ] }`처럼 `items`만 적어도 된다. MAP에 없는 블록·항목, 크기가 맞지 않는 원본 값, 형식이 틀린 값은 그 블록만 건너뛰고 알린다.
  - 값 목록: "목록 ▾" 단추로 지금 보이는(검색으로 거르고 정렬한) 행을 표로 꺼내고 넣는다. 엑셀에서 값을 한꺼번에 고칠 때 쓴다.
    - "목록 복사"는 엑셀에 바로 붙는 탭 구분 글을 클립보드에 넣고, "목록 내보내기"는 CSV(UTF-8)로 저장한다. 열은 장치, IOName, 블록, 항목, 주소, 표현, 값이다.
    - "목록 붙여넣기"(클립보드)와 "목록 불러오기"(CSV·탭 구분 파일)는 블록(없으면 IOName)과 항목 이름으로 찾아 값만 쓴다. 쓰기 전에 줄마다 지금 값 → 새 값과 상태(바꿈·같음·건너뜀, 건너뛰는 이유)를 보여 주고, "N개 쓰기"를 눌러야 쓴다. 바뀌는 블록마다 한 번에 쓴다(에뮬레이터 쪽 쓰기).
    - 머리줄이 있으면 열 순서는 상관없어서, 꺼낸 표에서 블록·항목·값만 남겨도 된다. 머리줄이 없으면 열 7개(꺼낸 모양), 3개(블록, 항목, 값), 2개(블록 또는 `블록.항목`, 값)로 본다. 항목이 하나뿐인 블록은 항목을 비워도 된다.
    - 건너뛰는 줄: 다른 장치의 줄, 없는 블록·항목, 형식이 틀린 값, 값 칸이 없는 줄, 앞에 나온 같은 항목. 값은 쓴 뒤 보일 모양으로 견줘서 `01`과 `1`처럼 적은 모양만 다르면 같은 값으로 보고 쓰지 않는다.
    - 파일은 UTF-8, UTF-16, CP949(엑셀에서 "CSV (쉼표로 분리)"로 저장한 한국어 파일)를 읽는다. 엑셀에서 열어 둔 파일도 읽는다. 엑셀은 `0001` 같은 값의 앞 0을 지우므로 그런 열은 텍스트 형식으로 둔다.
    - 장치 전체를 그대로 되살리는 것은 메모리 상태가 맡는다(원본 워드를 그대로 쓴다).
- **통신:** 클라이언트 접속·끊김과 클라이언트가 쓴 주소·값. 기록이 아직 없으면 클라이언트를 붙일 주소와 포트를 보인다.
  - "읽기" 스위치를 켜면 클라이언트가 읽은 주소와 돌려준 값도 요청 블록마다 한 줄씩(구분 "읽기") 보인다. 켜 둔 동안만 모은다. 클라이언트는 주기적으로 읽어서 줄이 빨리 쌓이므로 필요할 때만 켠다.
  - 검색(주소, 태그, HEX), 구분 칩(전체/쓰기/연결/끊김), "내부 쓰기" 스위치(워크플로우·태그 탭이 쓴 것)로 거른다.
  - 일시정지하면 새 기록을 모아 두었다가 다시 보기를 누를 때 넣는다. 내보내기는 보이는 줄을 CSV(UTF-8)로 저장한다.
  - 줄을 고르면 아래 "패킷 상세"에 쓰거나 읽은 값의 HEX/ASCII와 MAP 항목별 값이 같은 색으로 나온다. 워드는 아래 바이트가 앞 글자다.
  - 통신 요약의 읽기 요청은 장치 메모리가 센 읽기 횟수(워드+비트)다. 시뮬레이터는 프레임 단위 수신·송신 수를 세지 않는다. 받은 쓰기(클라이언트가 쓴 횟수)·재연결은 화면을 연 뒤에 센다.
  - 통신 이상: 도구 줄의 "통신 이상"으로 펼친다. 아래 [통신 이상 흉내](#통신-이상-흉내)를 본다.
- **기록 파일:** 진행·통신 기록을 날짜마다 파일에 남긴다. 화면의 일시정지·거르기·줄 수 제한과 관계없이 모두 남는다. 통신 탭 도구 줄의 폴더 단추로 연다.
  - `comm-yyyyMMdd.log`: 시각, 장치, 구분(쓰기·내부 쓰기·연결·끊김·통신 이상·알림), 주소, 크기, 태그, 데이터(쓴 값 전체 HEX). `logs.reads`를 켜면 클라이언트 읽기(구분 "읽기", 데이터는 돌려준 값)도 남는다.
  - `run-yyyyMMdd.log`: 시각, 장치, 워크플로우, 실행 번호, 구분, 노드, 상태, 글. 에뮬레이터가 삼킨 오류도 여기에 남는다.
  - `remote-yyyyMMdd.log`: 원격 제어로 상태를 바꾼 요청과 거절한 요청(401, 403). 시각, 보낸 곳, 요청, 경로, 상태, 내용. 토큰은 남기지 않는다.
  - 탭으로 나눈 UTF-8이라 Excel에 붙여 넣거나 열 수 있다. 실행 중에도 읽을 수 있다.
  - 간격 트리거 워크플로우(살아 있음 토글 같은 것)는 기본으로 실패·취소만 남긴다. 통신 기록의 내부 쓰기는 그대로 남는다.
  - 설정 화면은 `logs`를 고치지 않고 저장할 때 그대로 둔다. 바꾸려면 설정 파일을 직접 고친다.
- **단축키:**

  | 키 | 하는 일 | 듣는 곳 |
  | --- | --- | --- |
  | F1 | 도움말 | 어디서나 |
  | Ctrl+O | 설정 열기 | 어디서나 |
  | Ctrl+N | 새 워크플로우 | 어디서나 |
  | Ctrl+S | 연 워크플로우 저장 | 어디서나 |
  | Ctrl+F | 찾기 칸으로 가기(워크플로우, 태그, 통신 기록 가운데 지금 탭의 것) | 어디서나 |
  | Ctrl+1 ~ Ctrl+4 | 워크플로우, 진행, 태그, 통신 탭 | 어디서나 |
  | F5 | 연 워크플로우 실행 | 워크플로우 탭 |
  | Ctrl+Z, Ctrl+Y, Ctrl+C, Ctrl+V, Ctrl+D, Delete | 되돌리기, 다시 하기, 노드 복사·붙여넣기·복제·삭제 | 워크플로우 탭(글 칸 밖) |
  | Ctrl+C | 고른 줄 복사(탭으로 나눈 글, 엑셀에 바로 붙는다) | 진행, 값 기록, 통신 표 |

- **오른쪽 단추 메뉴:**
  - 장치 카드: 주소 복사, 클라이언트 연결 한 번 끊기(새 접속은 받는다), 연결 끊고 새 접속 막기·다시 받기. 고르지 않은 장치에도 쓴다. 고른 장치와 열어 둔 편집은 그대로다.
  - 진행: 워크플로우 열기, 줄 복사, 모두 지우기.
  - 통신: 이 주소로 찾기, 태그 탭에서 보기(그 값이 든 블록으로 거른다), 줄 복사, 데이터 복사(값 전체. 워드는 HEX, 비트는 0과 1), CSV로 저장, 모두 지우기.
  - 값 기록: 줄 복사, CSV로 저장, 모두 지우기.
  - 워크플로우 카드, 캔버스, 태그 표의 메뉴는 위의 각 항목에 적었다.
- **도움말:** 오른쪽 위 물음표 단추나 F1. 사용 순서, 연결이 안 될 때 볼 것, 단축키가 있다. 지금 탭에 맞는 주제가 먼저 나오고, 낱말로 찾는다. 메인 창을 막지 않아 보면서 따라 할 수 있다.
- **설정 열기·설정 편집·다시 시작:** 오른쪽 위 단추. 다시 시작은 설정·MAP·워크플로우를 다시 읽는다.
- **알림:** 메시지 상자는 되돌릴 수 없는 일의 확인(워크플로우 삭제, 저장 안 한 변경, 설정의 오류·주석)에만 쓴다.
  - 저장·열기 실패, 검사 결과, 쓰지 못한 값 같은 알림은 창 위 알림 막대에 뜬다. 성공은 잠깐 뒤 저절로 닫히고, 경고·오류는 × 로 닫을 때까지 남는다.
  - 상태 줄 오른쪽 "알림"을 누르면 지나간 알림(최근 300개)이 시각과 함께 보인다. 안 본 경고·오류 수가 배지로 붙고, 목록을 열면 0이 된다. Esc로 닫는다.
  - **태그·항목 칸(돋보기):** 치면 맞는 이름이 바로 걸러진다. 이름·IOName·주소(`d2001`)·단어 머리글자(`lsr` → LOT_START_REQ)로 찾고(그렇게 하나도 없으면 흔한 줄임말 `status` → STATE·`req` → REQUEST와 MAP 주석의 설명 `포트 상태`로, 그래도 없으면 `_`로 이은 글을 낱말로 나눠 다시 찾는다), `req.qty`처럼 블록과 항목을 함께 치면 두 칸이 한 번에 채워진다. ↑↓와 Enter로 고르고, Esc로 닫고, Ctrl+Space나 돋보기로 모두 본다. 목록은 설정의 MAP 파일에서 직접 읽어 장치를 띄우지 못했어도 나온다. 목록에 없는 글도 그대로 적을 수 있다.
  - 트리거의 항목 칸을 비우면 그 블록의 하나뿐인 항목을 본다. 어느 항목인지 칸 아래에 적힌다. 항목이 여럿인 블록이면 경고가 나온다.
  - 경고가 있는 노드는 캔버스 카드 모서리에 ⚠가 붙고, 마우스를 올리면 글이 나온다.
  - 태그 탭에서 줄을 오른쪽 단추로 누르면 그 항목을 고른 노드의 태그로 넣거나, 노드·트리거의 함께 볼 조건에 지금 값과 함께 더한다.
  - **목록 칸(함께 볼 조건, `while`, 쓸 값·읽을 값 목록):** 줄마다 태그·항목·비교·값 칸이 있는 표로 고친다. 줄을 더하고 빼고 위아래로 옮긴다. "글로 보기"를 누르면 파일에 적히는 글을 바로 고친다. 줄이 40개를 넘으면 글로 먼저 보인다. 파일에는 늘 글로 저장하고, 고치지 않은 줄은 적혀 있던 그대로 둔다.
  - 없는 이름은 칸 아래에 노란 경고와 비슷한 이름이 나오고, 누르면 그 이름으로 고친다. 저장은 막지 않는다.
  - 쓸 값이 항목에 들어가지 않으면(1워드 정수에 65536, 10글자 칸에 11글자) 칸 아래에 알린다. 자리표시가 든 값은 실행할 때 정해지므로 보지 않는다.
  - 블록 전체에 쓰는 쉼표 값의 수가 항목 수와 다르면 알리고, "항목별 줄로 바꾸기"를 누르면 쓸 값 목록의 `항목 = 값` 줄로 옮긴다.
  - 형식이 틀린 값(워크플로우 속성 칸, 설정의 포트)은 칸 테두리가 빨개지고 칸 옆에 이유가 나온다. 태그 탭의 값 칸은 빨갛게 남아 고치거나 Esc로 되돌린다.
- **밝게/어둡게:** 오른쪽 위 해·달 단추로 바꾼다. 고른 것은 `%LOCALAPPDATA%\NexaEmulator\theme.txt`에 남는다. Windows 고대비를 켜면 그 색을 따른다(실행 중에 켜고 꺼도 따라간다).
- **칸 너비:** 옆 칸과 워크플로우 속성 칸의 경계를 끌어 너비를 바꾼다(경계를 Tab으로 고르고 ←·→로도 된다). 경계를 두 번 누르면 처음 너비로 돌아간다. 바꾼 너비는 `%LOCALAPPDATA%\NexaEmulator\layout.txt`에 남는다.
- **끄기:** 접속을 받는 장치가 있을 때 창을 닫으면 끌지 묻는다. "다음부터 묻지 않는다"를 켜고 끄면 묻지 않는다. 다시 묻게 하려면 `layout.txt`에서 `askOnClose` 줄을 지운다.
- **표의 열:** 머리글의 경계를 끌면 너비가, 머리글을 끌면 순서가 바뀐다. 머리글을 오른쪽 단추로 누르면 열을 숨기고 다시 보이거나, 너비와 순서를 처음대로 돌린다. 이것도 `layout.txt`에 남는다(예: `grid.TagGrid.블록=180`).

#### 창 없이 띄우기(콘솔 모드)

화면이 필요 없는 PC(시험 장비 옆, 원격 접속, 작업 스케줄러)에서는 `dist\NexaEmulator.Console.exe`로 띄운다. 같은 폴더의 DLL을 같이 쓰고, 설정 파일·워크플로우·기록 파일은 화면과 똑같다.

```powershell
.\NexaEmulator.Console.exe samples\emulator.yaml            # Ctrl+C로 끝낸다
.\NexaEmulator.Console.exe samples\emulator.yaml --check    # 띄우지 않고 설정과 워크플로우를 검사한다
.\NexaEmulator.Console.exe samples\emulator.yaml -v --seconds 60
.\NexaEmulator.Console.exe --version                       # 버전과 커밋을 보이고 끝낸다
.\NexaEmulator.Console.exe samples\emulator.yaml --expect samples\emulator.expect.yaml --report out\expect.xml
.\NexaEmulator.Console.exe samples\emulator.yaml --expect samples\emulator.expect.yaml --free-ports   # 화면이 같은 설정을 띄워 둬도 빈 포트에 따로
.\NexaEmulator.Console.exe samples\scenario\emulator.yaml --expect "samples\scenario\*.expect.yaml" --report out\expect.trx   # 폴더의 기대 파일을 모두
.\NexaEmulator.Console.exe --replay logs\comm-20261219.log --target 127.0.0.1:5000   # 통신 기록 재생(아래)
.\NexaEmulator.Console.exe --bench 127.0.0.1:5000 --connections 4 --requests 2000    # 부하 시험(아래)
.\NexaEmulator.Console.exe samples\emulator.yaml --mcp      # 에이전트가 부르는 MCP 서버(아래)
.\NexaEmulator.Console.exe samples\emulator.yaml --init-agent   # 그 폴더에 NexaCoder 키트를 쓴다(아래)
```

- 장치마다 받는 주소·포트와 워크플로우 수, 쓴 초기값·메모리 상태를 먼저 적고, 그 뒤로 연결·끊김, 통신 이상, 끝난 실행(간격 트리거는 빼고), 워크플로우 실패·알림, 에뮬레이터 오류를 한 줄씩 적는다(`시각 [장치] 수준: 내용`).
- `--verbose`(`-v`)는 받은 쓰기와 노드 하나하나의 진행까지 적는다. `--seconds N`은 N초 돌고 끝낸다.
- Ctrl+C·Ctrl+Break나 콘솔 창 닫기를 받으면 워크플로우를 멈추고 장치를 닫은 뒤 기록 파일을 비우고 끝낸다. 닫다가 멈추면 Ctrl+C를 한 번 더 누른다.
- `--check`는 설정 편집 화면의 검사에 더해 장치마다 워크플로우 파일을 모두 읽어, 컴파일 오류(오류)와 MAP에 없는 태그·항목(경고, 비슷한 이름 제안)을 파일 이름과 함께 적는다. 트리거를 적지 않은 파일(손으로 돌릴 때만 돈다. 같은 폴더의 다른 워크플로우가 `flow.call`·`flow.repeat`으로 부르는 것은 빼고)과, 노드가 둘 이상인데 다른 노드와 이어지지 않은 노드, 갈라진 두 길(`true`·`false` 등)이 다시 만나는데 둘 다 기다려(`joinPolicy: all`) 돌지 않는 노드, `plc.wait`의 `timeout`을 잇지 않아 시간이 지나면 트리거의 요청이 켜진 채로 끝나는 것도 경고다. 워크플로우 폴더에 `이름.yaml`처럼 저장해 읽지 않는 워크플로우도 경고다(이름이 `.workflow`로 끝나는 파일만 돈다). 밖에서 고친 파일을 폐쇄망 PC에 올리기 전에 돌려 본다. `--strict`를 붙이면 경고만 있어도 종료 코드 2다.
- 종료 코드: 0 정상(기대 시험은 모두 통과), 1 인자 오류(재생·쓰기 부하 시험에서 이 PC가 아닌 대상을 확인하지 않은 것도), 2 설정·기대 파일·통신 기록을 읽지 못했거나 `--check`에서 오류(`--strict`면 경고도), 3 띄우지 못한 장치가 있다(하나도 못 띄웠으면 바로 끝난다), 4 실패한 기대가 있다, 5 재생·부하 시험에서 거절되거나 응답을 못 받은 요청이 있다, 6 같은 설정 파일로 이미 돌고 있다, 7 서비스 설치·제거 실패, 8 기대 시험을 끝내기 전에 멈췄다(Ctrl+C), 9 기대는 모두 통과했지만 `--report` 결과 파일을 쓰지 못했다.
- 설정은 명령줄로만 받는다(화면처럼 마지막으로 연 파일을 찾지 않는다).
- 같은 설정 파일로는 하나만 돈다(화면이나 다른 콘솔 창, 서비스가 돌고 있으면 종료 코드 6). 화면도 이미 돌고 있는 설정이면 장치를 띄우지 않고 알린다. 그쪽을 멈춘 뒤 다시 시작을 누른다. 설정 파일이 다르면 여럿 띄워도 된다(포트는 달라야 한다). `--check`는 막지 않는다.
- 기대 시험에 `--free-ports`를 붙이면 설정의 포트 대신 빈 포트에 따로 띄워, 같은 설정이 화면·서비스에서 돌거나 포트를 다른 프로그램이 써도 돌린다. 하나만 도는 표시를 잡지 않고, 설정의 원격 제어와 기록 파일은 쓰지 않는다(그쪽과 섞이지 않게). 실제 클라이언트는 붙지 않으므로 클라이언트 쪽 움직임은 기대 파일의 client 단계로 적는다.

#### Windows 서비스로 두기

PC를 켜면 로그온 없이 에뮬레이터가 뜨게 한다. **관리자 PowerShell**에서 설치한다. 설정 파일은 전체 경로로 적히고, 서비스는 권한이 작은 LocalService 계정으로 돈다(예전 판은 LocalSystem).

```powershell
C:\Nexa\NexaEmulator.Console.exe C:\Nexa\emulator.yaml --install-service --service-name NexaEmulator-EQ01 --remote 8790
sc.exe start NexaEmulator-EQ01
Invoke-RestMethod http://127.0.0.1:8790/api/health     # 상태 끝점
.\NexaEmulator.Console.exe --uninstall-service --service-name NexaEmulator-EQ01
```

- 설치는 sc.exe로 서비스를 만든다: 자동 시작(지연), 실패하면 5초·5초·60초 뒤 다시 띄운다(하루 지나면 횟수를 처음부터). `--remote`·`--verbose`를 주면 서비스 명령줄에도 넣는다. 이름(기본 `NexaEmulator`)을 달리하면 설정 파일마다 서비스를 둘 수 있다.
- 콘솔에 쓰던 줄은 기록 폴더의 `service-날짜.log`에 쓴다. `logs.folder`를 비우면 LocalService 프로필 아래로 가므로, 설정에 `logs: folder: logs`처럼 적어 둔다. 설치할 때 그 기록 폴더에 LocalService의 수정 권한을 준다.
- LocalService는 사용자 폴더(`C:\Users\…`)와 네트워크 경로의 파일을 읽지 못한다. 실행 파일·설정·MAP·IOConfig·워크플로우 가운데 읽지 못할 파일이 있으면 설치하지 않고, 파일 이름과 권한을 주는 `icacls` 명령을 보인다(종료 코드 7). `C:\Nexa` 같은 폴더에 두면 된다.
- 예전 판으로 설치한 서비스는 LocalSystem 그대로다. 지우고(`--uninstall-service`) 다시 설치하면 바뀐다.
- 서비스를 멈추면(또는 PC를 끄면) 워크플로우를 멈추고 장치를 닫는다. 설정 오류 등으로 실행기가 스스로 끝나면 그 종료 코드로 서비스가 멈추고, 복구 설정이 다시 띄운다.
- 상태 끝점은 원격 제어의 `GET /api/health`다. 켜 둔 장치가 모두 떠 있으면 200 `{"status": "ok", ...}`, 띄우지 못한 장치가 있으면 503 `degraded`와 장치별 이유. 받지 않기(suspend)로 멈춘 장치는 세기만 한다.
- 관리자 권한이 없으면 sc.exe가 거부하고 종료 코드 7이다.
- 설치가 되는 PC인지 미리 보려면 관리자 PowerShell에서 `.\tools\Test-Service.ps1`을 돌린다. 시험용 서비스(`NexaEmulatorCheck`)와 폴더(`C:\NexaServiceCheck`)를 만들어 설치·시작·강제 종료 뒤 다시 뜨기·제거를 보고 모두 지운다. CI도 push와 PR마다 돌린다.

#### 기대 시험(`--expect`)

클라이언트와 주고받는 순서를 자동으로 확인할 때 쓴다. 기대 파일(YAML)에 "REQ가 1이 되면 3초 안에 REPLY가 1"처럼 적고 `--expect`로 주면, 장치를 띄운 채 조건을 보다가 통과·실패를 적고 끝난다. 실패한 기대가 있으면 종료 코드 4. 다 보기 전에 Ctrl+C로 멈추면 그때까지 실패가 없어도 통과가 아니라 8이다. `--report`를 주면 결과를 JUnit XML로(확장자가 `.trx`면 TRX로) 써서 CI 보고 도구가 읽는다. 결과 파일을 쓰지 못하면 9다. 샘플은 `samples\emulator.expect.yaml`이고, CI(`build.yml`)가 dist로 이것을 돌린다.

기대 파일 이름에 `*` `?`를 쓰면(예: `--expect "*.expect.yaml"`) 그 폴더 바로 안의 맞는 파일을 이름 순으로 하나씩 돌린다(하위 폴더는 보지 않는다). 하위 폴더까지 보려면 맨 끝 폴더를 `**`로 적는다(`--expect "**/*.expect.yaml"`: 그 폴더 것 먼저, 하위 폴더는 이름 순. `.`으로 시작하는 숨은 폴더와, 기대 파일이 아닌 `.yaml`이 있는 폴더는 다른 설비의 설정 폴더로 보고 들어가지 않는다). 결과에는 하위 폴더의 파일을 설정 파일 폴더 기준 경로로 적는다. 파일마다 장치를 새로 띄우므로 앞 파일이 쓴 값이나 돌던 워크플로우가 뒤 파일에 섞이지 않는다. 끝에 파일마다 한 줄씩 결과를 모으고, 결과 파일에는 모두 넣는다(JUnit은 파일마다 testsuite 하나, TRX는 시험 이름 앞에 기대 파일 이름). 종료 코드는 가장 나쁜 것(멈춤 8 → 기대 파일 오류 2 → 실패 4 → 결과 파일 9 → 못 띄운 장치 3)이다. 맞는 파일을 모두 읽은 뒤에 띄우므로 하나라도 틀리면 아무것도 돌리지 않고 2로 끝난다. 상대 경로면 지금 폴더에서 찾고, 맞는 파일이 없으면 설정 파일 폴더에서 찾는다(MCP `emu_expect`와 같다). 두 곳 다 맞는 파일이 하나도 없으면 띄우지 않고 경고만 하고 0으로 끝난다(키트의 자동 검사가 기대 파일이 생기기 전부터 돌 수 있게). CI에서 기대 파일이 빠졌는지 보려면 이름을 하나씩 적는다.

화면에서도 돌린다: 위쪽의 "기대 시험"을 누르면 설정 파일 폴더의 기대 파일(`*.expect.yaml`)과 "모두 돌리기"(둘 이상일 때), "다른 기대 파일 고르기…"가 나온다. 콘솔 `--expect F --free-ports`와 같아서 장치를 빈 포트에 따로 띄우므로, 화면이 띄운 장치·붙은 클라이언트·값은 그대로다. 결과는 알림에 남는다: 제목은 요약 한 줄(예: "기대 파일 2개 중 1개 통과 (기대 3개 중 2개 통과)"), 자세한 내용은 기대마다의 통과·실패이고 통과하지 못했으면 진행 기록까지 붙는다(알림 목록에서 다시 본다). 창을 닫으면 돌던 시험은 멈춘다.

```yaml
name: LOT 시작 핸드셰이크
device: EQ01_PLC                # 장치가 여럿일 때만. 모든 run·기대·단계에 쓰인다(그 안에 device를 적으면 그것이 먼저)
timeout: 60s                    # 이 안에 정해지지 않은 기대는 실패
run:                            # 띄운 뒤 실행할 워크플로우(선택)
  - workflow: reference         # id나 이름
    delay: 1s
expectations:
  - name: REQ 뒤 3초 안에 응답
    when: LOT_START_REQ.REQ = 1             # 거짓→참이 될 때마다
    then: LOT_START_REPLY.REPLY = 1; LOT_START_REPLY.RESULT = 1
    within: 3s                                   # 기본 3s
    count: 1                                     # 적어도 이만큼 일어나야 통과(기본 1, 0이면 안 일어나도 된다)
  - name: 시작하면 원격 모드
    then: EQ_STATUS.MODE = 1                   # when 없이: 시작부터 within 안에
  - name: 거절하지 않는다
    never: LOT_START_REPLY.RESULT = 2       # 끝날 때까지 한 번도 참이면 안 된다
```

- 조건은 워크플로우의 "함께 볼 조건"과 같다(`태그.항목 = 값`을 `;`로 나눠 여럿, `match: any`면 하나라도). 연산은 `=`, `!=`, `>`, `>=`, `<`, `<=`.
- 조건과 `write`·`wait`는 나눠 적어도 된다. `when: { LOT_START_REQ.REQ: 1 }`, `then: { LOT_START_REPLY: { REPLY: 1, RESULT: 1 } }`, `- 태그.항목 = 값` 목록, 트리거처럼 적은 `{ tag: LOT_START_REQ, item: REQ, value: 1 }`은 모두 `;`로 이은 글과 같다. 조건은 값 앞에 비교를 적는다(`COUNT: ">= 5"`). 나눠 적은 조건의 이름은 이름 바꾸기가 고치지 못해, 바꿀 이름이 거기 있으면 그 파일을 고치지 않고 알린다.
- 파일 모양이 틀리면 몇 행 몇 열이 왜 틀렸는지와 함께 기대 하나의 예와 쓸 수 있는 키를 보인다.
- then이 when보다 먼저 참이었던 기대는 장치가 답하지 않아도 통과한다(엉뚱한 신호를 볼 때 흔하다). 결과는 통과지만 그 줄 끝에 "then이 when보다 먼저 참이었다"고 적는다. `--strict`를 붙이면 실패다(종료 코드 4). 키트의 자동 검사는 `--strict`로 돈다.
- then 값의 `{태그.항목}`은 when이 참이 된 순간의 값으로 바뀐다(요청 값을 돌려주는지 볼 때).
- 블록이 아닌 이름 하나만 적으면(`OPERATOR_CALL_EVENT = 0`) 그 이름의 항목이 있는 블록을 찾아 `블록.항목`으로 읽고, 그렇게 읽었다고 한 줄 적는다(when·then·never, client의 write·wait, 값의 `{이름}`). 그 이름의 항목이 둘 이상의 블록에 있으면 그대로 두고 없는 태그로 알린다.
- 장치 메모리가 바뀔 때마다(클라이언트·워크플로우 쓰기) 바로 보고, 그 사이에도 50ms마다 본다. 장치를 띄운 뒤부터 본다(시작 워크플로우가 먼저 쓴 값은 then만 쓴 기대로 본다).
- when·then 기대가 모두 정해지면 timeout 전에 끝난다. never만 있으면 timeout(또는 `--seconds`, 둘 중 짧은 것)까지 본다.
- 클라이언트 쪽은 아래 `client` 단계, 실제 클라이언트 프로그램, 시험용 클라이언트(`tools\MCProtocolTestSet`), 원격 제어(`?as=client`, 아래), 또는 워크플로우로 흉내 낸다.

**클라이언트 단계(`client`).** 기대 파일 안에서 클라이언트 쪽을 흉내 낸다. 적은 차례대로, 장치가 받는 포트에 MC 3E 일괄 쓰기(바이너리)를 보내고 응답을 기다린다. 클라이언트 쓰기이므로 `source: client` 쓰기 트리거가 걸리고, 통신 기록에 "쓰기"로 남고, 넣어 둔 통신 이상도 받는다.

```yaml
client:
  - write: LOT_START_REQ.LOT_ID = LOT-0001; LOT_START_REQ.QTY = 25; LOT_START_REQ.REQ = 1
    delay: 1s                    # 이만큼 기다렸다가 쓴다(시작 워크플로우가 초기값을 쓴 뒤에)
  - wait: LOT_START_REPLY.REPLY = 1
    within: 3s                   # 기본 3s. 지나면 실패하고 남은 단계는 하지 않는다
  - write: LOT_START_REQ.REQ = 0
  - wait: LOT_START_REPLY.REPLY = 0
  - delay: 2s                    # write·wait 없이 delay만 적으면 쉬기만 한다
```

- 한 단계에 `write`나 `wait` 하나를 적는다. 장치가 여럿이면 `device`도 적는다. `wait`에는 `match: any`도 쓴다.
- `write`는 워크플로우의 쓸 값 목록과 같다(`;`나 줄바꿈으로 나눔). 블록마다 일괄 쓰기 하나를, 처음 나온 블록 순서대로 보낸다. 적은 항목이 걸친 워드(비트 장치는 점)만 보내고, 그 사이의 다른 항목은 보내기 직전의 값을 담는다. 값의 자리표시 `{태그.항목}`은 쓸 때의 값으로 바뀐다. 이름이나 값이 틀리면 띄우기 전에 알린다.
- `wait`는 메모리가 바뀔 때마다 바로 보므로 잠깐 참이 됐다 돌아가도 놓치지 않는다. 값의 자리표시는 그 단계를 시작할 때 바꾼다.
- 결과에는 "클라이언트 단계" 하나로 맨 앞에 나온다(끝낸 단계 수/모든 단계 수). 장치가 거절하거나(이상 종료 코드) 응답이 5초 안에 오지 않거나 wait가 제때 참이 되지 않으면 실패한다.
- `client`가 있으면 단계가 모두 끝나고(실패해도) when·then 기대가 모두 정해질 때 끝난다. never만 있으면 마지막 단계에서 끝나므로, 더 보려면 마지막에 `delay` 단계를 둔다. `expectations` 없이 `client`만 적어도 된다.

#### 원격 제어(HTTP, JSON)

스크립트·시험 도구가 띄운 장치를 다루게 한다. 설정에 `remote:`를 적거나 콘솔 모드에 `--remote 8790`을 주면 켜진다(화면도 설정의 `remote`를 따른다). **127.0.0.1에서만 받는다. `remote.token`을 정하지 않으면 인증이 없어, 이 PC에 로그인한 모든 사용자의 프로그램이 태그를 쓸 수 있다.** 브라우저가 다른 사이트에서 보낸 요청(Origin 헤더, 127.0.0.1·localhost가 아닌 Host, JSON이 아닌 본문)은 거절한다. http.sys를 쓰지 않아 관리자 권한이나 URL 예약이 필요 없다. 포트를 못 열면 장치는 그대로 돌고 경고만 낸다.

| 요청 | 하는 일 |
| --- | --- |
| `GET /api` | 경로 목록 |
| `GET /api/health` | 감시용: 켜 둔 장치가 모두 떠 있으면 200 `ok`, 아니면 503 `degraded`(띄우지 못한 장치와 이유). 가동 시간·프로세스 id·클라이언트 수 |
| `GET /api/status` | 버전, 장치마다 받는 중·주소·클라이언트 수·통신 이상·워크플로우 수 |
| `GET /api/devices/{장치}/tags` | 모든 블록·항목과 지금 값(태그 값 목록과 같다) |
| `GET /api/devices/{장치}/tags/{태그}[/{항목}]` | 블록의 항목 값들, 또는 항목 하나 |
| `PUT /api/devices/{장치}/tags/{태그}/{항목}` | `{"value": "1"}` 항목 하나 쓰기(에뮬레이터 쓰기). `?as=client`면 클라이언트 쓰기(아래) |
| `PUT /api/devices/{장치}/tags/{태그}` | `{"values": {"REQ": "1", "QTY": 25}}` 한 블록의 여러 항목을 한 번에. `?as=client`도 된다 |
| `GET /api/devices/{장치}/workflows` | 워크플로우 id·이름·트리거·실행 중·정지 |
| `POST /api/devices/{장치}/workflows/{id}/run` | 실행(202). `?wait=true`면 끝날 때까지 기다려 상태를 돌려준다 |
| `POST /api/devices/{장치}/workflows/{id}/pause`, `/resume` | 정지·재개(화면의 정지와 같다) |
| `GET`·`PUT`·`DELETE /api/devices/{장치}/faults` | 통신 이상 보기·넣기·모두 끄기. `{"scope": "writes", "tag": "LOT_START_REPLY", "delayMs": 0, "response": "errorEndCode", "endCode": "C05B", "count": 2, "disconnectEverySeconds": 0}` |
| `POST /api/devices/{장치}/disconnect`, `/suspend`, `/resume` | 클라이언트 연결 끊기, 연결 끊고 새 접속 막기, 다시 받기 |
| `GET`·`PUT /api/devices/{장치}/snapshot` | 메모리 상태(태그 탭 "상태 저장"과 같은 JSON) 받기·되돌리기 |

```powershell
$api = "http://127.0.0.1:8790/api/devices/EQ01_PLC"
Invoke-RestMethod "$api/tags/LOT_START_REPLY"
Invoke-RestMethod "$api/tags/LOT_START_REQ/REQ" -Method Put -ContentType application/json -Body '{"value": 1}'
Invoke-RestMethod "$api/workflows/reference/run?wait=true" -Method Post
Invoke-RestMethod "$api/faults" -Method Put -ContentType application/json -Body '{"scope": "reads", "delayMs": 3000}'
```

- 장치·태그·워크플로우 이름은 경로에 URL 인코딩해 넣는다. 장치 이름은 대소문자를 가리지 않는다.
- 값은 글자나 숫자(`1.5E3`처럼 적은 그대로), true/false는 1/0. 틀리면 400과 `{"error": "이유"}`, 없는 이름은 404.
- `remote.token`(16자 이상)을 정하면 상태 확인(`/api/health`)까지 모든 요청에 `Authorization: Bearer 토큰`(또는 `X-Api-Token: 토큰`)이 있어야 한다. 없거나 틀리면 401. 여러 사람이 쓰는 PC나 서비스로 띄울 때 정한다. 토큰은 설정 파일에 그대로 적히므로 파일을 읽을 수 있는 사용자를 정해 둔다. 만들기: `[guid]::NewGuid().ToString("N")`.

  ```powershell
  Invoke-RestMethod "$api/tags/EQ01_LOT_START_REPLY" -Headers @{ Authorization = "Bearer $token" }
  ```
- 연결은 한 번에 64개까지다(넘으면 바로 닫는다). 상대가 응답을 10초 안에 읽지 않으면 닫는다.
- 바꾼 것은 화면의 장치 알림과 콘솔에 `원격: …`으로 남는다. 보낸 곳과 거절한 요청까지는 `remote-날짜.log`에 남는다. 쓰기는 통신 기록 파일에도 에뮬레이터 쓰기로 남는다.
- 태그 쓰기는 기본이 에뮬레이터 쓰기라 `source: client` 쓰기 트리거가 걸리지 않는다. 클라이언트 요청을 흉내 내려면 `?as=client`를 붙인다. 그러면 장치가 받는 포트로 MC 3E 일괄 쓰기(적은 항목이 걸친 워드만, 사이의 값은 그대로)를 보내므로 트리거가 걸리고, 통신 기록에 클라이언트 쓰기로 남고, 통신 이상도 받는다. 장치가 받지 않기 중이면 409, 장치가 거절하거나 응답이 없으면 502다.

  ```powershell
  Invoke-RestMethod "$api/tags/LOT_START_REQ?as=client" -Method Put -ContentType application/json -Body '{"values": {"QTY": 25, "REQ": 1}}'
  ```

#### 에이전트 도구(MCP, `--mcp`)

NexaCoder나 Claude Code 같은 에이전트가 사양서를 보고 워크플로우·기대 파일을 쓸 때 부르는 도구를 내놓는다. 장치 목록, MAP 찾기, 노드 목록, 검사, 기대 시험, 띄운 장치의 읽기·쓰기가 있다. 콘솔 모드의 stdio MCP 서버(한 줄에 JSON-RPC 하나, UTF-8)라 따로 설치할 런타임이 없다. 입력이 닫히면 띄운 장치를 닫고 끝난다.

**NexaCoder 키트(`--init-agent`).** 설비 폴더(설정 파일이 있는 폴더)에서 한 번 부르면 NexaCoder가 읽을 두 파일을 쓴다. 이 폴더에서 NexaCoder를 열면 바로 쓸 수 있다.

```powershell
C:\NexaEmulator\NexaEmulator.Console.exe emulator.yaml --init-agent
C:\NexaEmulator\NexaEmulator.Console.exe emulator.yaml --init-agent --update   # 새 버전의 키트로 바꾼다(옛 파일은 .bak)
```

- `AGENTS.md`: 폴더의 파일(장치마다 포트·MAP·워크플로우 폴더), 규칙(MAP·설정은 시킬 때만 고친다, 이름은 MAP에서 찾는다), 워크플로우를 쓰는 순서. NexaCoder는 이 파일을 요청마다 시스템 프롬프트에 넣고, 요청에 "워크플로우"·"시나리오"·"기대 시험" 같은 말이 있으면 그 순서(`## Recipe: 워크플로우`)를 요청 앞에 붙인다.
- `nexacoder.json`: 이 exe를 MCP 서버 `plc`로(도구 이름 `plc_emu_tags` 등), 워크플로우(그 폴더의 다른 파일도)·설정·MAP을 고친 요청이 끝나면 `--check --strict`를 돌리는 자동 검사(`build.checks`. 폴더와 하위 폴더의 기대 파일을 모두 돌리는 `--expect **/*.expect.yaml --strict --free-ports` 검사도 둔다. 모델이 기대 파일을 워크플로우 폴더 같은 하위 폴더에 써도 들어가고, 나중에 만든 기대 파일도 들어가고, 기대 파일이 없으면 띄우지 않고 통과한다. 제한 시간은 지금 기대 파일마다 timeout + 15초에 60초를 더한 것, 적어도 300초), 읽기만 하는 도구(`emu_devices`, `emu_tags`, `emu_nodes`, `emu_check`, `emu_read`, `emu_log`)는 묻지 않는 규칙. 저장소 설정의 MCP 서버라 처음 시작할 때 NexaCoder가 묻는다.
- 키트는 모델에게 워크플로우·기대 파일에 드는 도구 다섯 개(`emu_devices`, `emu_tags`, `emu_nodes`, `emu_check`, `emu_expect`)만 보인다(`nexacoder.json`의 `"tools"`). 도구 설명은 요청마다 컨텍스트를 쓴다: 12개면 약 5천 자, 다섯 개면 약 2천 자다. 8K 컨텍스트 모델(Qwen3-VL 8B)로 재 보니 12개를 다 보일 때 NexaCoder의 첫 요청이 7,778/7,900 토큰이라 대화에 1천 토큰쯤만 남았다. 컨텍스트가 넉넉한 모델에 띄우기·쓰기·읽기·실행 도구도 주려면 그 줄을 지운다.
- 설정에서 장치·MAP·워크플로우 폴더를 읽어 채우고, exe 경로는 부른 exe의 전체 경로로 적는다. NexaEmulator를 옮기면 `nexacoder.json`의 exe 경로(MCP 서버와 검사마다)를 모두 고친다. 기대 파일이 늘어 모두 돌리는 데 제한 시간이 모자라면 expect 검사의 `timeoutSeconds`를 늘린다.
- 이미 있는 파일은 덮어쓰지 않는다. NexaEmulator를 새 버전으로 바꾼 뒤 키트도 새 내용(규칙, 검사)으로 바꾸려면 `--init-agent --update`로 부른다. 내용이 다른 파일만 옛 것을 `AGENTS.md.20261223-101500.bak`처럼 남기고 새로 쓴다(같은 파일은 건드리지 않는다). 고쳐 썼던 내용은 .bak에서 옮긴다. 지금 `--check --strict`가 실패하는 폴더면 경고로 알린다. 그대로 두면 모델이 처음 고칠 때 그것도 고치라고 받는다.
- 설정 파일 폴더 밖의 MAP·IOConfig는 자동 검사가 보지 않는다(부를 때 알린다).

직접 붙일 때:

```jsonc
// NexaCoder: nexacoder.json. 붙는지는 nexacoder mcp로 본다(도구 이름 앞에 서버 이름이 붙는다: plc_emu_tags).
"mcpServers": {
  "plc": { "command": "C:/NexaEmulator/NexaEmulator.Console.exe", "args": ["C:/설비/emulator.yaml", "--mcp"] }
}
```

```powershell
claude mcp add plc -- C:\NexaEmulator\NexaEmulator.Console.exe C:\설비\emulator.yaml --mcp   # Claude Code
```

| 도구 | 하는 일 |
| --- | --- |
| `emu_devices` | 장치, MAP·IOConfig, 워크플로우 폴더(새 파일을 둘 곳)와 워크플로우(id·이름·트리거·오류 수), 띄운 상태. 경로는 설정 파일 폴더 기준. 워크플로우가 24개를 넘으면 장치마다 id만 보이고, `device`를 주면 그 장치만 자세히 |
| `emu_tags` | MAP에서 블록·항목 찾기(이름 일부, 밑줄로 나눈 낱말의 앞 글자, 주소. 하나도 없으면 흔한 줄임말 `status` → STATE·`req` → REQUEST와 MAP 주석의 설명으로, 그래도 없으면 `port_status_request`처럼 이어 적은 글을 낱말로 나눠 다시 찾는다). `device`를 비우면 모든 장치에서 찾는다. 사양서의 신호를 MAP 이름으로 바꿀 때 쓴다. 찾은 블록에는 MAP 주석의 설명을 붙인다 |
| `emu_nodes` | 쓰는 법. `part: workflow`(기본)는 워크플로우(축약형)와 노드 목록(노드마다 한 줄: 포트·속성), `part: expect`는 기대 파일, `part: all`은 일하는 순서와 노드 속성 설명까지 모두. 노드 하나의 속성 뜻·기본값은 `type`. 쓰기 전에 먼저 부른다 |
| `emu_check` | `--check`와 같다(`strict`) |
| `emu_expect` | `--expect`와 같다. 새로 띄워 기대 파일을 돌리고 결과와 진행 기록을 돌려준다(모두 통과하면 결과 줄만). `*.expect.yaml`처럼 고르면 맞는 파일을 이름 순으로 모두. `verbose`면 받은 쓰기와 노드 진행까지. 같은 설정이 화면·서비스에서 돌면 빈 포트에 따로 띄운다(`freePorts`로 직접 고를 수도 있다) |
| `emu_start`, `emu_stop` | 띄워 두기(`freePorts`면 빈 포트에 따로. 노드마다의 진행은 빼고 보인다: `emu_log`로 본다), 닫기 |
| `emu_write` | 쓰기(`태그.항목 = 값; …`). 기본은 클라이언트처럼 MC 일괄 쓰기(`?as=client`와 같다), `as: emulator`면 에뮬레이터 쓰기 |
| `emu_read`, `emu_run`, `emu_log` | 값 읽기, 워크플로우 실행(끝까지 기다려 결과와 그동안의 진행 기록), 진행 기록(`since`로 이어 읽는다) |
| `emu_api` | 원격 제어 API를 그대로 부른다(통신 이상, 끊기, 받지 않기, 정지·재개, 스냅숏) |

- 파일은 쓰지 않는다. 워크플로우와 기대 파일은 에이전트가 제 쓰기 도구로 쓴다(diff와 되돌리기가 남게). 작성 도구는 부를 때마다 설정과 워크플로우 폴더를 새로 읽으므로 쓰고 → `emu_check` → 고치고 → `emu_expect`를 되풀이한다.
- NexaCoder는 모델이 부르지 않아도 검사를 돌릴 수 있다. `build.checks`에 적으면(`--init-agent`가 적는다), 워크플로우·설정 파일을 고친 턴이 끝날 때 콘솔 `--check --strict`가 돌고, 실패하면 출력이 모델에게 돌아가 같은 턴에서 고친다. 기대 시험까지 보려면 `--expect **/*.expect.yaml --strict --free-ports`를 두 번째 검사로 둔다(`--init-agent`가 넣는다. 폴더와 하위 폴더의 기대 파일을 모두 돌리므로 기대 파일을 더 만들어도 고칠 것이 없다). `--free-ports`가 없으면 같은 설정 파일이 화면이나 서비스로 돌고 있을 때 띄우지 못해 실패한다(종료 코드 6).

  ```jsonc
  "build": {
    "checks": [
      { "name": "emulator", "files": ["*.workflow", "emulator*.yaml"], "command": "C:\\NexaEmulator\\NexaEmulator.Console.exe emulator.yaml --check --strict" }
    ]
  }
  ```
- 실행 도구는 원격 제어 API를 HTTP로 부른다. `emu_start`는 빈 포트에 원격 제어를 켠다(설정의 토큰은 그대로 쓴다). 같은 설정 파일이 서비스·화면에서 돌고 있으면 띄우지 않고 설정의 `remote` 주소(또는 `url`로 준 주소)에 붙는다. 붙었을 때는 `emu_log`를 쓸 수 없다. 그쪽 원격 제어가 꺼져 있으면 붙지 못한다고 알린다. 워크플로우를 시험만 할 때는 `freePorts: true`로 빈 포트에 따로 띄운다(그쪽 장치와 값이 섞이지 않는다).
- `emu_expect`는 `emu_start`로 띄워 둔 장치를 먼저 닫는다(기대는 새로 띄운 장치로 본다). 같은 설정이 화면·서비스에서 돌면 그쪽은 그대로 두고 빈 포트에 따로 띄워 시험한다(`--free-ports`와 같다). 그래서 화면을 닫지 않고 워크플로우를 고치고 시험할 수 있다.
- 포트를 다른 프로그램(다른 설정을 연 화면 등)이 써서 띄우지 못하면 결과 끝에 `freePorts`를 쓰라고 적는다.
- 기대 파일의 상대 경로는 서버를 띄운 폴더에서, 없으면 설정 파일 폴더에서 찾는다.
- 결과는 작은 모델(컨텍스트 12K 안팎)도 쓰게 짧게 돌려준다: 시나리오 샘플(장치 3대, 워크플로우 51개)에서 `emu_devices` 1.3K자, `emu_nodes` 2.7K자, 통과한 `emu_expect` 0.6K자, `emu_start` 0.7K자. 서버 설명(initialize의 instructions)은 일하는 순서만 담는다.
- 인자나 설정이 틀리면 도구 오류(`isError`)로 까닭을 돌려준다. 실패한 기대는 오류가 아니라 결과다(종료 코드 4를 적는다).
- stdout에는 MCP 메시지만 쓴다. 사람이 볼 줄과 에뮬레이터 오류는 stderr로 간다. 기록 파일은 콘솔 모드처럼 남는다(빈 포트에 따로 띄운 것은 남기지 않는다).

#### 통신 기록 재생(`--replay`)

통신 기록 파일(`logs\comm-날짜.log`)에 남은 클라이언트 쓰기(구분 "쓰기")를 클라이언트처럼 다시 보낸다. 현장에서 남긴 기록으로 같은 순서를 에뮬레이터에 다시 일으켜 워크플로우·클라이언트 반응을 본다. 설정 파일 없이 쓰고, 대상에 MC 3E 일괄 쓰기(워드 1401 0000, 비트 "×N점"은 1401 0001)로 기록의 시각 간격대로 보낸다.

```powershell
.\NexaEmulator.Console.exe --replay logs\comm-20261219.log --target 127.0.0.1:5000                      # 기록 간격 그대로
.\NexaEmulator.Console.exe --replay comm.log --target 127.0.0.1:5000 --device EQ01_PLC --from 09:30 --to 10:00 --speed 10 -v
.\NexaEmulator.Console.exe --replay comm.log --target 127.0.0.1:5000 --speed max --ascii                # 기다리지 않고, ASCII로
```

- **대상은 이 PC가 기본이다.** 루프백(`127.0.0.1`, `::1`, `localhost`)이 아니면, 보내기 전에 대상 주소(`호스트:포트`)를 콘솔에 그대로 입력해야 한다. 다르게 입력하면 보내지 않고 종료 코드 1로 끝난다. 이 PC의 LAN 주소와 다른 컴퓨터 이름도 확인을 받는다. 확인을 건너뛰는 옵션은 없고, 파이프로 넘긴 입력이나 작업 스케줄러·스크립트에서는 이 PC가 아닌 곳에 쓰지 못한다.
- **끊기거나 응답이 없으면 그 자리에서 멈춘다.** 다시 붙지 않고, 남은 쓰기는 보내지 않으며, 종료 코드 5로 끝난다. 응답을 못 받은 마지막 쓰기는 대상에 이미 쓰였을 수 있으니 값을 확인하고 다시 시작한다(`--from`으로 이어서 할 수 있다).
- 쓰기 사이의 간격은 기록보다 좁아지지 않는다. 앞 쓰기의 응답을 받은 때부터 재므로, 응답이 늦으면 뒤의 쓰기도 그만큼 밀리고 전체 시간은 기록보다 조금 길다. `--speed max`는 간격 없이, 응답을 받는 대로 다음을 보낸다.
- 내부 쓰기(에뮬레이터·워크플로우가 쓴 것)·읽기·연결·알림 줄은 건너뛴다. 읽지 못한 쓰기 줄은 경고로 앞 5개를 보인다.
- 기록에 쓰기가 있는 장치가 여럿이면 `--device`로 하나를 고른다. `--from`·`--to`는 그날 시각(`HH:mm[:ss]`)이나 `yyyy-MM-dd HH:mm[:ss]`이고 경계를 넣는다.
- 거절(이상 종료 코드)과 실패(시간 초과·끊김)는 줄마다 적고, 하나라도 있으면 종료 코드 5다. 거절은 응답을 받은 것이라 멈추지 않고 이어 간다. Ctrl+C로 멈추면 이미 보낸 쓰기의 응답까지 보고 끝난다. `-v`는 보낸 쓰기도 모두 적는다.
- 기록에는 값만 있고 클라이언트의 읽기 응답 처리는 없다. 쓰기 사이에 클라이언트가 무엇을 읽고 판단했는지는 다시 일으키지 않는다.

#### 부하 시험(`--bench`)

연결 여러 개로 같은 주소를 읽거나 써서 응답 시간과 처리량을 잰다.

```powershell
.\NexaEmulator.Console.exe --bench 127.0.0.1:5000 --address D2000 --count 10 --connections 4 --requests 2000
.\NexaEmulator.Console.exe --bench 127.0.0.1:5000 --address D2100 --write --seconds 30 --interval 100
```

```text
부하 시험: 127.0.0.1:5000, 읽기 D2000×10, 연결 4, 요청 2000개, 바이너리
부하 시험 끝: 요청 2000개, 정상 2000, 거절 0, 실패 0, 0.34초, 초당 5837.5개
응답 시간(ms): 최소 0.13, 평균 0.55, 중간 0.24, 90% 0.40, 99% 12.99, 최대 37.93
```

- 연결마다 요청 하나를 보내고 응답을 받으면 다음을 보낸다(`--interval`이 있으면 그만큼 쉰다). `--requests`는 모든 연결을 합친 수이고, `--requests`·`--seconds`가 없으면 1000개.
- `--write`는 요청 차례 번호를 쓴다. 클라이언트가 보는 주소나 워크플로우 트리거가 걸린 주소는 피한다. 이 PC가 아닌 대상이면 재생처럼 주소를 입력해 확인한다(읽기는 묻지 않는다).
- 응답 시간은 요청을 보내기 시작해 응답을 다 받기까지다(같은 PC면 네트워크보다 프로세스 일정이 더 크게 보인다). 통신 이상(지연·오류)을 같이 넣어 클라이언트 설정값을 잡는 데도 쓴다.
- 거절·실패가 하나라도 있으면 종료 코드 5. 읽기는 실패한 연결을 0.1초 뒤에 다시 붙이고, `--write`는 한 연결이라도 끊기거나 응답이 없으면 모든 연결을 멈춘다.

### 워크플로우

워크플로우는 장치의 `workflowFolder`에 있는 `*.workflow` 파일(NexaFramework.Workflow canonical v2 JSON) 하나에 하나씩 들어 있다. 화면에서 만들고 저장하면 된다.

**글로 쓸 때(축약형).** 편집기 없이 손이나 스크립트·에이전트로 쓸 때는 아래처럼 줄여 써도 읽는다(`--check`, 화면, 실행 모두). 화면에서 저장하면 전체 모양으로 다시 쓴다.

```json
{
  "id": "lot-start-reply",
  "name": "LOT 시작 요청 응답",
  "trigger": { "on": "write", "tag": "LOT_START_REQ", "item": "REQ", "value": "1" },
  "nodes": [
    { "id": "check", "type": "plc.check", "label": "수량 확인", "properties": { "tag": "LOT_START_REQ", "item": "QTY", "op": ">", "value": "0" } },
    { "id": "ok", "type": "plc.write", "properties": { "tag": "LOT_START_REPLY", "item": "RESULT", "value": "1" } },
    { "id": "ng", "type": "plc.write", "properties": { "tag": "LOT_START_REPLY", "item": "RESULT", "value": "2" } },
    { "id": "reply", "type": "plc.write", "joinPolicy": "any", "properties": { "tag": "LOT_START_REPLY", "item": "REPLY", "value": "1" } },
    { "id": "wait_off", "type": "plc.wait", "properties": { "tag": "LOT_START_REQ", "item": "REQ", "value": "0" } },
    { "id": "late", "type": "log", "properties": { "message": "클라이언트가 5초 안에 REQ를 내리지 않았다." } },
    { "id": "clear", "type": "plc.write", "joinPolicy": "any", "properties": { "tag": "LOT_START_REPLY", "value": "0,0" } }
  ],
  "edges": [
    "check.true -> ok -> reply",
    "check.false -> ng -> reply -> wait_off",
    "wait_off.matched -> clear",
    "wait_off.timeout -> late -> clear"
  ]
}
```

- 맨 위에 `id`, `name`, `description`, `trigger`, `nodes`, `edges`만 적는다(`id`를 비우면 파일 이름). `trigger`는 아래 트리거 표와 같다.
- 생략하면 채우는 것: `version`, `metadata`, 노드의 `joinPolicy`(`all`. `true`·`false`처럼 갈라진 길이 다시 만나는 노드는 `any`), `properties`, `ports`(노드 형식에서), 기본값이 있는 속성(비교 `eq`, `plc.wait`의 `timeoutMs` 5000), 연결 id(`e1`, `e2`…). 노드의 `type`은 `typeId`, `label`은 화면에 보이는 이름이다.
- 연결은 `"보내는노드.포트 -> 받는노드"`로 적는다. 나가는 포트가 하나뿐인 노드(`plc.write`, `log` 등)는 포트를 생략하고, `"a -> b -> c"`처럼 이어 적을 수 있다(가운데 노드의 `.포트`는 나가는 포트). 받는 포트는 늘 `in`이다. `{ "from": "a.out", "to": "b" }` 객체로도 적는다. 시작과 끝은 적지 않아도 된다. `"a -> end"`나 `"start -> a"`로 적으면 그런 id의 노드가 없을 때 거기서 시작하고 끝나는 것으로 읽는다.
- 정수 속성은 `"3000"`처럼 글로, 비교는 `>=`처럼 적어도 된다.
- 노드에 바로 적은 그 형식의 속성(`{ "id": "ok", "type": "plc.write", "tag": "LOT_START_REPLY", "value": "1" }`)은 `properties`로 옮겨 읽는다. 그 형식에 없는 키면 그 형식의 속성 이름을 알린다(예: `노드 'wait1'에 적은 duration: 노드의 키가 아니다(plc.wait의 속성: …).`).
- `trigger`에 모르는 키나 `on` 값이 있으면 오류다(예: `{ "type": "signal" }`). 예전에는 수동 트리거로 읽혀 알아채기 어려웠다.
- 읽지 못한 파일은 틀린 곳을 한 번에 알린다: 포트를 골라야 하는 연결은 `edges`에 적을 글을 그대로, 노드·연결에 잘못 적은 키는 그 노드의 속성 이름과 적을 자리를. `--check`는 처음 읽지 못한 파일에 맞는 모양의 예도 하나 붙인다.
- 틀리면 어디가 왜 틀렸는지 알린다. 예: `노드 'check'에 나가는 포트 'yes'가 없다(있는 포트: true, false).`
- 전체 모양(`graph`가 있는 파일)도 같은 규칙으로 빈 것을 채워 읽는다. 다 적힌 파일은 그대로 읽는다.

**트리거** (`metadata.extensions["nexa.plcemu"].trigger`):

| on | 뜻 | 속성 |
| --- | --- | --- |
| `startup` | 장치가 시작할 때 한 번 | |
| `write` | 클라이언트가 블록에 써서 그 항목 값이 조건에 맞게 바뀔 때(거짓→참) | `tag`, `item`, `op`, `value`, `source`(`client` 기본: 클라이언트가 쓴 것만, `any`: 에뮬레이터가 쓴 것도), `also`·`match`(아래 "여러 조건"), `whileRunning` |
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
- `write` 트리거의 `tag`에 변수를 넣으면 맞는 블록을 모두 지켜본다. 예: `PORT_MOVE_REQUEST_{$port}_BLOCK`. 예제는 `samples\ports`의 `port-move`다.
  - 쓰인 블록의 그 자리 글(`01`)을 `$port`에, 블록 이름을 `$triggerBlock`에 넣고 실행한다. `$triggerBlock`은 변수가 없는 `write` 트리거에서도 쓴다.
  - 트리거의 `item`·`value`·`also`에서도 같은 변수를 쓴다. 태그에 없는 변수를 쓰면 트리거가 걸리지 않으며, 편집할 때 경고한다.
  - "한 번에 하나"와 `whileRunning`은 변수 값마다 따로 센다. 01이 도는 중에 02가 와도 돈다. 진행 탭과 기록에는 `#12 (port=02)`로 남는다.
  - 화면이나 원격 제어로 실행하면 쓰인 블록이 없으므로 맞는 첫 블록의 값으로 돌고, 그 값을 실행 시작 줄에 적는다.
- 서로 다른 워크플로우는 동시에 돈다. 같은 항목에 쓰면 나중에 쓴 값이 남는다.
- 한 워크플로우 안에서 한 노드가 두 갈래로 나가면 두 갈래는 동시에 돈다.

**노드:**

| typeId | 하는 일 | 속성 |
| --- | --- | --- |
| `plc.write` | 항목에 값을 쓴다. 항목을 비우면 블록 전체에 쉼표로 이은 값을 쓴다(클라이언트와 같은 모양). 값을 비우면 빈 글자를 쓴다(글자 항목 지우기. 숫자 항목이면 경고). 여러 항목은 `writes`에 한 줄씩 적는다(아래). | `tag`, `item`, `value`, `writes` |
| `plc.check` | 값을 한 번 보고 `true`/`false` 포트로 나간다. | `tag`, `item`, `op`, `value`, `also`, `match` |
| `plc.wait` | 값이 조건에 맞을 때까지 기다린다. 시간이 지나면 `timeout` 포트로 나간다. | `tag`, `item`, `op`, `value`, `timeoutMs`, `also`, `match` |
| `plc.copy` | 읽을 항목의 지금 값을 쓸 항목에 그대로 쓴다. 클라이언트가 쓴 ID를 다른 항목으로 되돌려 줄 때 쓴다. | `fromTag`, `fromItem`, `tag`, `item` |
| `plc.read` | 항목 여러 개의 지금 값을 실행 변수에 넣는다. 한 줄에 하나씩 적는다(아래). | `reads` |
| `delay` | 정한 시간만큼 기다린다. | `ms` |
| `log` | 진행 기록에 글을 남긴다. | `message` |
| `var.set` | 실행 변수에 값을 넣는다. 값의 자리표시를 바꿔 넣는다(`{$count+1}`로 하나 더하기). | `name`, `value` |
| `var.random` | `min`~`max`(둘 다 포함) 사이의 정수 하나를 골라 변수에 넣는다. | `name`, `min`, `max` |
| `var.check` | 변수 값을 한 번 보고 `true`/`false` 포트로 나간다. | `name`, `op`, `value` |
| `flow.chance` | `percent`%로 `yes`, 아니면 `no` 포트로 나간다. 가끔 나는 알람·불량을 흉내 낸다. | `percent` |
| `flow.call` | 같은 장치의 다른 워크플로우(id나 이름)를 돌리고 끝날 때까지 기다린다. 성공하면 `out`, 아니면 `failed`. | `workflow`, `args` |
| `flow.repeat` | 다른 워크플로우를 `count`번(0이면 `while`이 참인 동안) 차례로 부른다. 차례(1부터)는 `index` 변수(기본 `index`)에 넣는다. `items`를 적으면 `count` 대신 그 값들을 차례로 넣는다. 다 돌면 `done`, 한 번이라도 실패하면 `failed`. | `workflow`, `count`, `items`, `while`, `match`, `index`, `args` |

- `tag`는 MAP의 블록 이름이다. IOConfig를 같이 쓰면 IOName도 된다.
- `item`은 블록 안의 항목 이름이다. 블록에 항목이 하나뿐이면 비워도 된다(`plc.check`, `plc.wait`, `plc.copy`, `write` 트리거). 값 하나짜리 블록(`PORT_MOVE_REQUEST_01_BLOCK` 같은)은 항목 이름을 몰라도 블록 이름만으로 가리킬 수 있다. 항목이 여럿인 블록에서 비우면 워크플로우 경고가 나오고 실행하면 실패한다. `plc.write`에서 비우면 블록 전체에 쓴다.
- `op`는 `eq` `ne` `gt` `ge` `lt` `le` 중 하나다. 두 값이 모두 숫자로 읽히면 숫자로 비교하고(`12345E-2` = 123.45), 아니면 글자로 비교한다(`eq`, `ne`만 된다).
- `plc.write`·`plc.check`·`plc.wait`의 `value`와 `log`의 `message`에는 자리표시를 넣을 수 있다. `{태그.항목}`은 실행할 때 그 항목의 지금 값으로 바뀐다(`{태그}`는 항목이 하나뿐인 블록). 뒤에 `+1`·`-2`를 붙이면 수를 더하거나 뺀다(값이 수여야 한다). 그 뒤에 `%`를 붙이면(`{태그.항목+1%}`) 더한 값이 읽은 항목의 폭을 넘을 때 돌아간다: 1워드 I는 65535+1이 0, SI는 32767+1이 -32768, 2워드는 32비트, 워드 비트·비트 장치 항목은 비트 수만큼이고 Multiplier도 따른다. 정수(I·SI) 항목에만 쓴다. `%`가 없으면 65535+1은 65536이 되어 1워드 항목에 쓰지 못한다. 끝의 `-숫자`는 이름일 수도 있어, 그 이름 전체로 된 항목·태그가 있으면 먼저 그것을 읽는다(`{블록.STEP-1}`은 항목 STEP-1). 늘 빼기로 읽게 하려면 `{블록.STEP - 1}`처럼 띄운다. 중괄호 글자는 `{{` `}}`로 쓴다. 예: 응답 블록 전체에 `1,{LOT_START_REQ.QTY+1}`, 응답 ID에 `{LOT_START_REQ.LOT_ID}`. 없는 태그·항목은 워크플로우 경고로 알려 준다. `plc.wait`은 기다리기 시작할 때 한 번 바꾼다.
- 쓸 값 목록(`plc.write`의 `writes`): 한 노드에서 여러 항목을 쓴다. 예제는 `startup-init`이다.
  - 한 줄에 하나씩 `태그.항목 = 값`을 적는다. `;`로도 나눈다. 노드의 `tag`를 적었으면 그 블록은 `항목 = 값`만 적는다. 값에 `;`나 앞뒤 빈칸이 있으면 `"…"`로 감싼다(안의 따옴표는 두 번).
  - 자리표시는 쓰기 전에 모두 바꾼다. 이름이나 값이 하나라도 틀리면 아무것도 쓰지 않고 노드가 실패한다.
  - 블록마다 한 번에 쓰고(`write` 트리거도 블록마다 한 번만 본다), 블록은 처음 나온 순서대로 쓴다. 블록끼리는 한 번에 바뀌지 않으므로 데이터 블록을 먼저, 요청·완료 비트를 마지막 줄에 적는다.
  - `item`이나 `value`를 같이 적으면 그것이 첫 줄이 된다.
- 읽을 값 목록(`plc.read`의 `reads`): 여러 항목을 변수로 읽는다. 예제는 `reference-features`의 끝에 있다.
  - 한 줄에 하나씩 `변수 = 태그.항목`을 적는다. `;`로도 나눈다. `req_ = LOT_START_REQ.*`는 블록의 모든 항목을 `$req_LOT_ID`, `$req_QTY`처럼 읽는다(변수에 쓸 수 없는 글자는 `_`).
  - 블록마다 메모리를 한 번만 읽는다. 자리표시 `{태그.항목}`을 여러 번 쓰면 그사이 클라이언트가 쓴 값이 섞일 수 있지만, 이렇게 읽은 같은 블록의 값은 모두 한 순간의 값이다.
  - 이름이 하나라도 틀리면 변수를 바꾸지 않고 노드가 실패한다.
- 이름 안의 변수: 번호만 다른 블록 여럿을 워크플로우 하나로 다룬다. 예제는 `samples\ports\emulator.yaml`이다.
  - 태그·항목을 적는 칸(`tag`, `item`, `fromTag`, `fromItem`), 쓸 값·읽을 값 목록, 함께 볼 조건과 `while`의 이름, 자리표시의 이름에 `{$변수}`를 넣는다. 예: `PORT_STATE_{$port}_BLOCK`, 값 `{PORT_STATE_{$port}_BLOCK.CARR_ID}`.
  - `{$port:00}`은 수의 앞을 0으로 채운다(1 → 01). 값에서도 쓴다(`{$port+1:00}`도 된다).
  - 이름 안에는 변수만 쓴다. 다른 항목의 값으로 블록을 고르려면 `plc.read`로 변수에 먼저 넣는다. 자리표시의 이름이 변수로 시작하면 `{ {$port}_BLOCK.ID}`처럼 띄운다(`{{`는 중괄호 글자다).
  - 실행할 때 푼다. 풀린 이름이 없으면 노드가 실패하고 변수 값까지 적는다. 진행 기록에는 원래 글을 괄호에 붙이고, 진행 탭에서 줄을 고르면 그 실행에서 풀린 이름과 주소를 아래에 보인다. 편집할 때는 맞는 블록이 하나도 없을 때만 경고한다.
- 되돌아가는 연결은 만들 수 없다. 반복할 부분은 다른 워크플로우로 두고 `flow.repeat`(횟수·조건)이나 `flow.call`로 부른다. 예제는 `reference-flow`다.
- 실행 변수(`var.*`):
  - 실행 하나마다 새로 생기고, 그 실행이 `flow.call`·`flow.repeat`로 부른 워크플로우와 같이 쓴다. 트리거로 따로 시작한 실행끼리는 나누지 않는다.
  - 이름은 글자·숫자·`_`(숫자로 시작하지 않음, 64자까지)이고 대소문자를 가리지 않는다. 값은 글자로 두고 비교·더하기에서 수로 읽는다.
  - 자리표시 `{$이름}`, `{$이름+1}`로 `plc.write`·`plc.check`·`plc.wait`의 값, `log` 내용, `var.set` 값에 쓴다. 함께 볼 조건·`while`에는 `$이름 >= 3`처럼 적는다. 정하지 않은 변수를 읽으면 그 노드가 실패한다.
- 호출(`flow.call`·`flow.repeat`):
  - 부른 워크플로우는 트리거·정지 상태와 관계없이 부른 쪽 실행 안에서 돌고, 부른 쪽이 멈추면 같이 멈춘다. 진행 탭에는 따로 실행 번호를 받아 "호출: 부른 워크플로우 #번호"로 남는다.
  - 호출은 8단계까지다. 자기 자신을 부르면 워크플로우 경고가 나오고, 실행하면 8단계에서 실패한다.
  - `args`: 부르기 전에 정할 변수를 한 줄에 하나씩(`;`로도 나눔) 적는다. 예: `port = 02; lot = {$lot}`. 값은 모두 먼저 바꾼 뒤에 넣는다. 변수는 부른 쪽과 같이 쓰므로 부른 뒤에도 남는다. `flow.repeat`는 돌 때마다 다시 넣는다(차례 변수를 쓸 수 있다).
  - `items`: `01,02,03`처럼 쉼표로 나눈 값. 자리표시를 먼저 바꾼 뒤 나누고, 빈 값은 뺀다. `while`을 같이 적으면 돌기 전마다 본다. 예제는 `samples\ports`의 `port-init`이다.
  - `flow.repeat`는 `count`가 0이면 `while`이 있어야 하고, 많아도 100000번에서 멈춘다. `while`은 돌기 전마다 다시 본다.
  - 실행 하나가 돌릴 수 있는 노드는 부른 워크플로우까지 모두 합쳐 500000번이다. 넘으면 `failed` 포트로 이어 가지 않고 맨 위 실행까지 실패한다(반복 안에서 반복을 부르면 횟수가 곱해진다).
- 여러 조건(여러 태그를 함께 보기). 예제는 `reference-features`의 아래 줄 ①~⑤다.
  - 이어 붙이기: `plc.check`의 `true`를 다음 `plc.check`로 이으면 "그리고", `false`를 이으면 "또는"이다. 갈래를 다시 합치는 노드는 `joinPolicy: any`로 둔다.
  - 함께 볼 조건: `plc.check`·`plc.wait`·`write` 트리거에 `also`를 적으면 본 조건과 함께 본다. `;`나 줄바꿈으로 나눠 `태그.항목 비교 값`을 적는다. 예: `EQ_STATUS.MODE = 1; EQ_SIGNAL.READY ≠ 0`. 비교는 `=` `!=`(`<>`, `≠`) `>` `>=`(`≥`) `<` `<=`(`≤`)나 `eq` `ne` `gt` `ge` `lt` `le`. 값에 자리표시 `{태그.항목}`을 넣으면 다른 태그와 비교한다.
  - `match`: `all`(기본, 모두 참이어야 참, 파일에는 적지 않는다) 또는 `any`(하나라도 참이면 참).
  - `plc.check`는 조건마다 지금 값과 참·거짓을 진행 기록에 남긴다. `plc.wait`은 묶은 조건이 같은 순간에 맞을 때까지 기다린다(관련된 블록 어디에 쓰여도 다시 본다).
  - `write` 트리거는 본 조건과 함께 볼 조건의 블록 어느 쪽에 쓰여도 다시 보고, 묶은 조건이 거짓에서 참으로 바뀔 때 한 번 실행한다. 예: `ALARM_CODE ≠ 0`에 `also: EQ_STATUS.RUN = 1` → 가동 중에 알람이 올라오거나, 알람 중에 가동이 켜지는 순간에 돈다.
  - 화면에서는 속성 탭(노드)과 트리거 탭의 "함께 볼 조건", "조건 묶기" 칸에 적는다. 잘못 적은 조건과 없는 태그·항목은 워크플로우 경고로 알려 준다.
- 워크플로우는 장치마다 따로 돈다. 다른 장치의 값을 읽거나 쓸 수 없다.

### 예제

**`samples\emulator.yaml`**: 장치 EQ01_PLC 하나(127.0.0.1:5000). MAP 형식을 두루 쓰는 작은 예제다. 같은 장치에 IOConfig를 더한 것이 `samples\emulator-ioconfig.yaml`이다.

| 워크플로우 | 트리거 | 하는 일 |
| --- | --- | --- |
| `startup-init` | 시작 | 초기값을 쓴다. |
| `alive-toggle` | 1초 간격 | ALIVE 비트를 뒤집는다. |
| `lot-start-reply` | REQ = 1 | LOT 시작 요청에 응답한다(수량이 0이면 NG). |
| `reference-flow` | 수동 | **참고: 변수·무작위·반복·호출.** 변수 정하기, 무작위 수, 변수로 글 만들기, `reference-flow-step`을 3번 반복·한 번 호출·조건(`$i <= 2`)이 참인 동안 반복, 변수 확인, 20% 확률 갈림을 한 번씩 쓴다. |
| `reference-flow-step` | 수동 | `reference-flow`가 부르는 쪽. 합계 변수에 1을 더하고 차례를 COUNT에 쓴다. 혼자 돌리면 `$total`이 없어 실패한다. |
| `reference-features` | 수동 | **참고: 워크플로우 기능 모음.** 노드 여섯 가지, 값 모양(비트 장치, 워드 비트, 정수 2워드, EXP, Multiplier, 글자), 블록 전체 쓰기, 두 갈래 동시 실행과 합치기(`all`/`any`), 참·거짓, `matched`·`timeout`, 여러 조건(이어 붙인 또는, 함께 볼 조건 모두·하나라도, 함께 기다리기)을 한 번씩 쓴다. 노드 이름에 기능을 적었다. 실행하고 진행 탭에서 순서를 본다. |

**`samples\ports\emulator.yaml`**: 장치 PORT_PLC 하나(127.0.0.1:5020). 번호만 다른 블록이 포트마다 있는 예제다.

| 워크플로우 | 트리거 | 하는 일 |
| --- | --- | --- |
| `port-init` | 시작 | 포트 번호 1, 2를 변수 `port`에 차례로 넣어 `port-init-one`을 부른다(`items`). |
| `port-move` | 클라이언트가 `PORT_MOVE_REQUEST_{$port}_BLOCK.REQ`를 1로 | 요청이 온 포트의 상태에 캐리어 ID를 옮기고 REPLY를 1로 쓴다. 요청이 0이 되면(또는 5초가 지나면) REPLY를 0으로 되돌린다. 포트마다 따로 돈다. |
| `port-init-one` | 수동 | `PORT_STATE_{$port:00}_BLOCK`에 초기값을 쓴다. |

**`samples\scenario\emulator.yaml`**: 시나리오 예제. 클라이언트의 PLC 처리 코드를 읽고, 클라이언트가 기대하는 설비 쪽 주고받기를 워크플로우로 만들었다.

- 장치 세 개(127.0.0.1): LOADER 5001, MAIN 5002, UNLOADER 5003. 클라이언트의 PLC 드라이버 세 개를 각 포트에 붙인다.
- MAP은 값 하나짜리 블록(`PORT_MOVE_REQUEST_01_BLOCK` 같은)으로 된 가짜다. 워크플로우는 블록 이름만 쓰므로, 실제 MAP으로 바꿔도 블록 이름이 같으면 그대로 붙는다.
- 기대 시험 `emulator.expect.yaml`: 작업 시작(연결 확인 → 레시피 확인 → 로트 검증 → 투입 준비 → 호스트 명령 START)을 클라이언트처럼 보내고 세 장치의 답을 본다. `--expect samples\scenario\emulator.expect.yaml`로 돌리고, 화면이 이 설정을 띄워 둔 채면 `--free-ports`를 붙인다.

클라이언트가 쓰면 설비가 답하는 것(트리거로 자동):

| 장치 | 워크플로우 | 클라이언트가 쓰는 것 | 설비의 답 |
| --- | --- | --- | --- |
| 셋 다 | `heartbeat-reply` | NETWORK_STATE = 1(링크 테스트) | 1초 뒤 0 |
| 셋 다 | `terminal-ack` | TERMINAL_WORD 뒤 TERMINAL_EVENT ≠ 0 | 3초 뒤 0(작업자 확인) |
| 셋 다 | `operator-call-ack` | OPERATOR_CALL_WORD 뒤 OPERATOR_CALL_EVENT ≠ 0(작업자 호출) | 2초 뒤 0 |
| 셋 다 | `ees-mode-change` | EES_MODE_CIM(바랄 모드) 뒤 EES_MODE_CHG_REQUEST = 1 | EES_MODE를 바랄 모드로 바꾸고 0. 0~2가 아니면 2(거절) |
| MAIN | `recipe-check` | RECIPE_ID, LOT_NO, PANEL_ID01~ 뒤 CHECK_RECIPE_WRITE = 1 | 0 |
| MAIN | `lot-validation` | RESULT_LOT_VALIDATION = 3 | 1(OK). LOT_NO가 `LOT-NG`면 2(NG) |
| LOADER | `input-ready` | EQUIPMENT_INPUT_READY_COMPLETE = 3 | 1 |
| LOADER | `host-command` | HOST_CMD_TYPE(1 START, 3 CANCEL, 5 PAUSE, 6 RESUME) 뒤 HOST_CMD_REQUEST = 1 | 0. START면 EQUIPMENT_STATE 1, CANCEL이면 3 |
| LOADER | `rfid-result` | RFID_IP_01 = 1(OK) 또는 2(NG) | 기록만 |
| MAIN | `apc-recipe-check` | APC_INFO_LIST, RECIPE_ID 뒤 CHECK_RECIPE_WRITE_APC = 1(APC 레시피) | 0 |
| MAIN | `apc-lot-validation` | RESULT_LOT_VALIDATION_APC = 3 | 1(OK). LOT_NO가 `LOT-NG`면 2(NG) |
| LOADER, MAIN | `panel-size-check` | PANEL_SIZE_X·Y 뒤 REQUEST_PANELSIZE = 3 | 둘 다 0보다 크면 1(OK), 아니면 2(NG) |
| MAIN | `thickness-check` | THICKNESS_RESERVE_01 뒤 REQUEST_THICKNESS = 3 | 0보다 크면 1, 아니면 2 |
| MAIN | `prodthick-check` | PRODTHICK_LOADER·UNLOADER 뒤 REQUEST_PRODTHICK = 3 | 둘 다 0보다 크면 1, 아니면 2 |
| UNLOADER | `host-command` | HOST_CMD_TYPE(9 언로더 취소 등) 뒤 HOST_CMD_REQUEST = 1 | 0 |
| UNLOADER | `cancel-reserve` | CANCEL_RESERVE_REQUEST_CARRIER_ID 뒤 CANCEL_RESERVE_CARRIER_REQUEST = 1 | 0 |

설비가 먼저 내는 것(수동 실행). 위에서부터 차례로 실행하면 캐리어 한 개, 패널 2장 로트가 한 바퀴 돈다.

1. LOADER `carrier-load`: LOAD_REQUEST(CARR_ID 비움) → 2초 → LOAD_COMPLETE(CARR_ID CST0001, AVAILABLE 1).
2. LOADER `carrier-validation`: REQUEST_CARR_VALIDATION_01 = 1, 1초 뒤 0. 결과는 `rfid-result`가 받는다.
3. 호스트가 작업을 시작한다: 위 표의 레시피 확인 → 로트 검증 → 투입 준비 → 호스트 명령(START). 클라이언트 설정에 따라 패널 크기·두께 확인도 묻는다.
4. MAIN `lot-start`: START_LOT_ID ← LOT_NO(복사), REPORT_LOT_START를 하나 늘린다(로트 시작 보고).
5. LOADER `panel-input`: LD_CURRENT_CARR_ID_01 ← PORT_CARR_ID_01(복사), REPORT_L_PICK_START_01 = 1, 2.
6. LOADER `panel-place`: REPORT_L_PLACE_START_01 = 1, 2. 클라이언트는 MAIN의 CIM_READED_PANELID01(클라이언트가 쓴 바코드 결과)에서 패널 ID를 읽는다.
7. UNLOADER `carrier-load`: 빈 캐리어 CST0101이 들어온다.
8. MAIN `panel-process`: PANEL_ID01·02를 START_PANEL_ID_01·END_PANEL_ID_01에 복사하고 REPORT_PANEL_START_01·END_01 = 1, 2. 설비에 따라 `zone-process`(존 01 시작·끝)와 `dv-report`(DV 값)도 낸다.
9. UNLOADER `panel-output`: REPORT_U_PLACE_START_01 = 1, 2. 클라이언트가 PRODUCT_OUT_REV_COUNT_01에 쓴 예약 장수를 놓을 때마다 하나씩 줄이고, 0이 되면 CARRIER_OUT_REV_FLAG_01 = 0.
10. UNLOADER `carrier-complete`(설비에 따라): UD_CARR_COMP_EVENT_01을 하나 늘린다. MAIN `lot-end`: END_LOT_ID ← LOT_NO, REPORT_LOT_END를 하나 늘린다.
11. LOADER·UNLOADER `carrier-unload`: UNLOAD_REQUEST → 2초 → UNLOAD_COMPLETE(CARR_ID는 남긴다).

그 밖의 수동 워크플로우:

| 장치 | 워크플로우 | 하는 일 |
| --- | --- | --- |
| LOADER | `equipment-pause`, `equipment-resume` | EQP_CMD_TYPE 5(일시 정지) 또는 6(재개), EQP_CMD_REQUEST 1. 클라이언트가 10초 안에 0으로 내리지 않으면 설비가 내린다 |
| LOADER | `loader-input-resume` | LOADER_INPUT_RESUME 1(APC 설비의 투입 재개). 클라이언트가 0으로 내린다 |
| LOADER | `lot-call` | REQUEST_LOT_CALL_SIGNAL을 하나 늘린다(다음 로트 호출) |
| LOADER | `port-state` | 누를 때마다 PORT_AVAILABLE_STATE_01을 2(고장)로, 또는 되돌린다(캐리어가 있으면 1, 없으면 0) |
| MAIN | `material-event` | 누를 때마다 자재 01 장착(1)·해제(2). 클라이언트가 결과를 쓰기를 10초 기다린다 |
| MAIN | `equipment-state` | 누를 때마다 EQUIPMENT_STATE 3 → 1 → 2 → 4 → 3 |
| MAIN | `apc-button` | 누를 때마다 APC_BUTTON_STATE 1 ↔ 0. APC 레시피는 1일 때만 받는다 |
| MAIN | `alarm` | ALM_MAIN_TEMP_HIGH 1 → 5초 → 0 |

클라이언트 코드에서 본, 지켜야 할 점:

- 신호 블록(PORT_MOVE_REQUEST, REQUEST_CARR_VALIDATION, REPORT_\*)은 값이 바뀌어야 이벤트로 잡히고, 대부분 0은 무시된다(예외는 아래). 예제는 이벤트 번호(1~4)나 패널 순번(1, 2)을 쓰고, 한 번만 쓰는 요청은 1초 뒤 0으로 내린다.
- 포트 이벤트는 CARR_ID·AVAILABLE·EVENT_TYPE을 먼저 쓰고 PORT_MOVE_REQUEST를 마지막에 쓴다. LOAD_REQUEST 때 CARR_ID가 비어 있어야 캐리어가 생기지 않는다. UNLOAD_COMPLETE 때는 CARR_ID를 남겨야 클라이언트가 그 캐리어를 지운다.
- 호스트 명령에 0으로 답할 때 HOST_CMD_TYPE과 HOST_CMD_LOT_ID는 건드리지 않는다. 클라이언트가 0을 받을 때 다시 읽는다.
- 클라이언트는 언로더 플레이스마다 MAIN의 CIM_READED_PANELID02를 읽는다. 비어 있으면 패널로 세지 않으므로 시작할 때 `NO_READ`로 둔다.
- 배출 예약 플래그(CARRIER_OUT_REV_FLAG_01)를 0으로 내리지 않으면 다음 예약이 막힌다.
- 알람 항목 이름(ALM_…)은 클라이언트의 알람 ID와 같아야 한다.
- 장치를 넘는 순서(로더 픽 → 메인 처리 → 언로더 플레이스)는 사람이 수동 실행으로 잇는다. 로트의 패널 수가 2장이 아니면 픽·플레이스 노드를 고친다.
- 클라이언트는 블록 이름이 아니라 항목 이름으로 처리를 고른다. 실제 MAP의 항목 이름이 예제와 같아야 한다.
- 값을 가리지 않는 신호가 있다: REPORT_LOT_START·END, REPORT_PANEL_DV_DATA·REPORT_LOT_DV_DATA, REPORT_MATERIAL_EVENT, UD_TRAY_COMP_EVENT. 0을 써도 한 번 더 보고되므로, 예제는 `{블록+1%}`로 값을 늘리기만 하고 0으로 내리지 않는다(65535 다음은 0으로 돌아간다. 값이 바뀌니 보고된다).
- 존 블록은 번호 앞에 밑줄이 없다(REPORT_ZONE_START01). EES_MODE가 0이면 클라이언트가 DV 보고를 무시한다.
- 쉼표가 든 글(DV_INFO_LIST)을 `plc.write`로 쓸 때는 항목 이름을 적는다. 항목을 비우면 블록 전체 쓰기로 보고 쉼표마다 나눈다.

**링크 테스트:** `heartbeat-reply`가 링크 테스트다. 클라이언트의 PLC 드라이버는 MAP의 LinkTest 설정에 따라 정한 간격(MAP마다 1~30초)으로 NETWORK_STATE에 1을 쓰고, 설비는 0으로 되돌린다.
클라이언트는 1을 받을 때마다 감시 시간(설정, 보통 30초)을 다시 재고, 1이 그대로 남아 시간이 지나면 경고 기록만 남긴다. 간격이 1초인 MAP이면 `hold` 노드를 0.3~0.5초로 줄인다.
소켓·HSMS의 링크 테스트는 다른 프로토콜이라 이 에뮬레이터와 관계없다.

**코드로 정해지지 않은 것**(예제는 아래처럼 정했다):

- 실제 항목 이름과 글자 길이는 클라이언트 MAP에 있다. 코드가 정한 길이는 TERMINAL_WORD·OPERATOR_CALL_WORD의 38자뿐이다.
- 바랄 EES 모드를 쓰는 블록: 예제 이름은 `EES_MODE_CIM`이다. 실제 이름으로 MAP과 `ees-mode-change`의 복사 노드를 바꾼다.
- EES_MODE_CHG_REQUEST의 답: 클라이언트는 0과 2를 모두 답으로 받는다(2면 EES_MODE가 바랄 모드인지 보고 아니면 실패를 띄운다). 예제는 0을 바꿈, 2를 거절로 쓴다.
- CHECK_RECIPE_WRITE의 답은 1이 아닌 값이면 되고, CHECK_RECIPE_WRITE_APC는 0만 받는다. 예제는 둘 다 0이다.
- 패널 크기·두께를 어느 장치에 묻는지와 값의 단위는 클라이언트 설정에 있다. 예제의 OK 기준(0보다 큼)은 가짜다. REQUEST_THICKNESS는 0도 OK로 본다.
- DV_INFO_LIST의 순서와 DV ID, 자재 값의 뜻(MATERIAL_TYPE 1 내구재·2 소모재, STATE 1 장착·2 해제, RESULT_CODE 0 OK·1 NG·2 시간 초과)은 클라이언트 설정과 상수에서 읽은 것이다.
- 언로더 작업 완료는 마지막 플레이스와 UD_CARR_COMP_EVENT 양쪽에서 보고된다. 어느 쪽을 쓰는지는 설비에 따라 다르다.
- 클라이언트는 설비의 일시 정지·재개 요청(EQP_CMD 5, 6)을 모두 작업 재개로 보고한다. 다른 종류는 기록만 남기고 0으로 내리지 않는다.
- 언로더 REQUEST_PORT_STATE: 클라이언트가 3을 쓰지만 설비 답을 받는 처리가 없다. 예제는 답하지 않는다.
- RFID_IP 3(캐리어 ID 수동 입력 창)과 0(설비가 내릴 때의 창)을 설비가 언제 쓰는지, CARRIER_CONFIRM_CHECK를 누가 1로 쓰는지는 찾지 못했다.
- 특정 설비에만 있는 것은 넣지 않았다: 매거진 배출(M_UNLOAD_REQUEST), 트레이 완료(UD_TRAY_COMP_EVENT), 챔버 스텝(REPORT_STEP_START·END), 지그 사용 확인(REPORT_MATERIAL_EVENT), 투입 모드 바꾸기(INPUT_MODE_CHG_REQUEST), 하위 설비 레시피 확인, 자재 잔량(MATERIAL_LEVEL). 필요하면 위와 같은 모양으로 만든다.

### MAP 형식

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
- SDBL은 정수 쪽에만 부호가 있다. `-2.5`는 정수 -2, 소수 5로 들어가고(클라이언트는 `-2.5`로 읽는다), `-0.5`는 나타낼 수 없어 쓰기를 거절한다(받으면 `0.5`가 된다).
- 같은 모양(표현·점수·배율) 항목끼리 `plc.copy`로 옮기면 워드를 그대로 옮긴다. `4464.10`처럼 글자로 다시 쓰면 바뀌는 값도 그대로 간다.
- EXP는 `가수E지수`로 쓴다. 에뮬레이터 화면에서는 `25.5`처럼 보통 수도 받아 `255E-1`로 쓴다.

### MAP을 쓸 때의 주의점

- **워드 비트 항목은 `Points="1:1"`(여러 비트면 `"n:n"`)로 적는다.** `Points="0:1"`이면 클라이언트에서 빈 값으로 읽히고 쓰기는 오류가 난다.
  - 에뮬레이터는 `0:1`을 1비트로 다루고 태그 탭에 경고를 낸다.
  - 실제 클라이언트 MAP이 어떻게 적혀 있는지 확인이 필요하다.
- **A 항목:** 남는 자리는 NUL로 채운다. 클라이언트에서는 `LOT-0001` 뒤에 공백이 붙어 보인다. 에뮬레이터 화면과 워크플로우 비교에서는 뒤 공백을 뗀다.
- **워드 단위 BIT 항목**(`Offset="1" Points="1" Representation="BIT"`)은 읽기와 쓰기가 서로 맞지 않는다. 비트는 `워드:비트`로 적는다.
- 비트 항목은 화면에서 MELSEC 표기(`W1000.1`)로 보인다.
- 에뮬레이터가 워드 비트 항목을 쓸 때는 그 비트만 바꾼다(시뮬레이터의 마스크 쓰기). 같은 워드의 다른 비트를 클라이언트가 동시에 써도 그 값을 덮지 않는다. 비트 장치 블록에서 항목 사이의 빈 점도 그대로 둔다.

### 통신 이상 흉내

클라이언트가 PLC 응답이 늦거나, 오류로 답하거나, 아예 답이 없거나, 깨지거나 끊긴 응답이 오거나, 연결이 끊길 때 어떻게 하는지(시간 초과, 재시도, 재연결, 알람) 본다.

설정한 포트에서는 에뮬레이터의 중계가 받고, MC 시뮬레이터는 127.0.0.1의 빈 포트에서 중계만 상대한다. 중계는 요청 프레임을 하나씩 읽어 고른 요청에만 이상을 넣고 나머지는 그대로 넘긴다. 바이너리·ASCII 3E·4E 프레임을 다 읽는다. 시뮬레이터는 3E만 알아듣기 때문에 4E는 시리얼 번호를 떼어 3E로 넘기고, 응답(이상 응답 포함)에 같은 시리얼 번호를 붙여 4E로 돌려준다. 중계가 모르는 바이트(3E·4E가 아닌 프레임)는 그대로 넘기고 이상을 넣지 않는다. 중계가 시뮬레이터에 붙거나 응답 하나를 받는 데 5초를 넘기면 그 클라이언트 연결을 닫고 진행 기록(run 파일)에 남긴다. 통신 이상의 응답 지연은 응답을 받은 뒤에 넣으므로 이 5초에 들지 않는다.

통신 탭 도구 줄의 "통신 이상"을 누르면 고른 장치의 칸이 펼쳐진다.

| 칸 | 뜻 |
| --- | --- |
| 대상 | 모든 요청, 읽기만(04xx), 쓰기만(14xx) |
| 태그 | 이 태그(블록)와 주소가 겹치는 읽기·쓰기만 고른다: 일괄(0401·1401), 랜덤(0403·1402), 다중 블록(0406·1406). 랜덤·다중 블록은 요청에 적힌 장치(블록) 중 하나라도 겹치면 요청 전체에 넣는다. Q/L 형식(하위 명령 0000·0001)만 본다. 비우면 주소로 고르지 않는다 |
| 명령 | 이 MC 명령만 고른다. 16진 4자리를 쉼표로(예: `0401, 1406`). 비우면 명령으로 고르지 않는다 |
| 지연(ms) | 고른 요청의 응답을 이만큼 늦게 보낸다(최대 60000). 쓰기는 바로 메모리에 들어가고 응답만 늦다 |
| 응답 | 정상(시뮬레이터 응답 그대로), 오류 코드(요청을 시뮬레이터에 넘기지 않고 이상 종료 코드로 답한다. 쓰기는 메모리에 들어가지 않는다), 응답 안 함(요청을 버린다. 연결은 남는다), 깨진 응답(종료 코드 뒤 데이터를 뒤집는다: 바이너리는 비트 반전, ASCII는 16진 글자 x를 F-x로. 데이터가 없는 쓰기 응답은 서브헤더를 뒤집는다. 쓰기는 메모리에 들어간다), 절반 뒤 끊기(응답의 앞 절반만 보내고 그 연결을 끊는다) |
| 오류 코드 | 16진수 이상 종료 코드. 기본 C059 |
| 횟수 | 고른 요청 중 앞의 몇 번에만 넣는다. 0이면 끌 때까지 계속. 재시도를 보려면 1 |
| 확률(%) | 고른 요청마다 이 확률로만 넣는다(1~100, 기본 100). 횟수는 실제로 넣은 것만 센다 |
| 시작(초)·동안(초) | 시간 창: 적용하고 "시작"초 뒤부터 "동안"초만 넣는다(주기 끊기도 같다). 동안 0이면 끌 때까지 |
| 끊기(초) | 이 간격마다 모든 클라이언트 연결을 끊는다(최대 3600). 새 접속은 받는다 |

- "적용"을 눌러야 들어간다. 다시 적용하면 횟수를 처음부터 센다. "모두 끄기"는 모두 0으로 돌린다. "지금 끊기"는 지금 붙은 연결만 한 번 끊는다.
- 켜져 있으면 장치 카드에 "! 통신 이상", 도구 줄 단추에 "통신 이상 켜짐"이 보인다(시간 창 밖이어도 켜져 있는 것으로 보인다). 오류 응답·응답 안 함·깨진 응답·절반 뒤 끊기·끊기는 통신 표에 알림 줄로 남는다(지연은 처음 한 번만).
- 원격 제어(`PUT /api/devices/{장치}/faults`)로도 같은 칸을 넣는다: `commands`, `probability`, `startAfterSeconds`, `durationSeconds`, `response`의 `corrupt`·`partial`.
- 설정 파일에는 남지 않는다. 다시 시작하거나 프로그램을 다시 열면 꺼진다.
- 장치 카드의 "연결 끊기"(받지 않기)와 다르다. 그것은 새 접속도 막고, 이것은 다시 붙는 것을 보려고 끊는다.

## SECS 시뮬레이터

장비나 호스트 대신 띄워 클라이언트와 SECS 메시지를 주고받는 프로그램이다(`NexaSimulator.exe`). PLC 에뮬레이터와는 다른 제품이라 따로 띄우고, 설정도 따로 기억한다.

```powershell
.\NexaSimulator.exe                                    # 지난번에 연 SMD와 연결 설정으로
.\NexaSimulator.exe samples\secs\example.smd           # SMD를 열고 시작
.\NexaSimulator.exe --profile host --role host --mode active --port 5000 --connect
```

| 옵션 | 내용 |
| --- | --- |
| `파일.smd` | 띄우면서 여는 SMD. 없으면 지난번에 열었던 파일. |
| `--profile 이름` | 창 배치와 연결 설정을 이름마다 따로 기억한다(예: `host`, `equipment`). 창 제목에 이름이 보인다. |
| `--role host\|equipment` | 역할. |
| `--mode active\|passive` | 접속 방식. |
| `--address 주소`, `--port 포트`, `--device 번호` | 주소, 포트(1~65535), Device ID(0~32767). |
| `--connect` | 띄우자마자 연결을 시작한다. |

- 여러 번 띄울 수 있다. 같은 PC에서 하나는 장비로 하나는 호스트로 띄워 서로 붙여 볼 때는 `--profile`로 설정을 나눈다.
- **한 번에 둘 띄우기:** `tools\Start-SecsPair.cmd`를 더블클릭하면 장비 창(Passive)과 호스트 창(Active)이 예제 SMD를 열고 떠서 서로 붙는다. 포트를 바꾸려면 `tools\Start-SecsPair.ps1 -Port 5010`, 붙이지 않고 띄우기만 하려면 `-NoConnect`를 준다.
- 옵션이 틀리면 사용법을 보이고 끝난다(종료 코드 1).

- **맡는 쪽:** 장비 또는 호스트. HSMS(TCP)의 Passive(포트를 열고 기다림)와 Active(접속함).
- **하는 일:** 메시지 정의(SMD)를 만들고 고친다. 메시지를 골라 보내고, 받은 요청에 답한다. 오간 메시지를 SMD와 비교한다. 로그 파일을 열어 보고, 로그에서 SMD를 만든다.
- **범위:** 메시지 수준의 시뮬레이터다. GEM 절차(통신·제어 상태 모델, 리포트 정의, 알람 관리 등)는 스스로 하지 않는다. 받은 요청에는 SMD에 적어 둔 응답 메시지를 그대로 보낸다. SECS-I(RS-232)는 없다. 창 하나가 연결 하나다.
- **통신:** HSMS 연결과 SECS-II 본문 읽기·쓰기는 NexaGEM의 `NexaGEM.SecsCore`가 한다(`lib\`).

**SMD가 없을 때:** SMD 없이도 쓸 수 있다.

- 빈 SMD로 연결하면 받은 메시지가 목록과 기록 파일에 남는다. 자동 응답은 S1F1과 S1F13에만 기본 답을 보내고, 다른 요청에는 답할 정의가 없어 답하지 않는다(클라이언트는 T3 시간 초과를 본다).
- 실제 로그가 있으면 [로그로 SMD를 만든다](#로그로-smd-만들기). 로그에 요청과 응답이 다 있으면 만든 SMD로 바로 자동 응답이 된다.
- 로그가 없으면 받은 메시지를 "SMD에 넣기"로 하나씩 넣거나, "로그 뷰어로" 보낸 뒤 "SMD 만들기…"로 한꺼번에 만든다. 자주 쓰는 메시지는 "표준 메시지 넣기"로 채운다.

### 연결

창의 틀은 PLC 에뮬레이터와 같다. 머리 줄에 이름, 버전, 연 SMD와 파일 단추(SMD 열기, 저장, 검사, 새 SMD, 다른 이름으로 저장), 옆 칸에 연결과 메시지 목록, 아래에 상태 줄이 있다. 오른쪽 위 물음표 단추나 F1로 도움말(사용 순서, 연결이 안 될 때, 단축키)을 연다.

옆 칸 위의 "연결"에 설정을 적고 "연결 시작"을 누른다.

- 역할, 방식, 주소, 포트, Device ID 칸은 "설정"으로 펴고 접는다. 접어도 요약 두 줄(장비 · Passive, 주소와 포트)은 보인다. 연결하는 동안에는 바꿀 수 없으므로 늘 접힌다. 창이 낮으면 스스로 접혀 메시지 목록에 자리를 준다. 사람이 펴거나 접은 뒤에는 그대로 둔다.
- 타이머와 통신 이상 흉내는 "타이머 · 통신 이상 흉내"를 누르면 오른쪽 위에 펴진다. 펴 둔 것은 다음에 열 때도 펴져 있다.

| 칸 | 내용 |
| --- | --- |
| 역할 | 시뮬레이터가 맡을 쪽. 클라이언트가 호스트면 장비를 고른다. |
| 방식 | Passive 또는 Active. 클라이언트와 반대로 고른다. |
| 주소, 포트 | Passive면 받을 주소와 포트(모든 주소는 `0.0.0.0`), Active면 상대 주소와 포트. 같은 PC면 `127.0.0.1`. |
| Device ID | 0~32767. 클라이언트와 같아야 한다. |
| T3, T5, T6, T7, T8 | 초. T3은 응답 제한, T5는 다시 접속하는 간격이다. |
| 링크 테스트 | 링크 테스트를 보내는 간격(초). 0이면 보내지 않는다. |
| 자동 응답 | 받은 요청에 스스로 답할지. 아래 [자동 응답](#자동-응답). |
| 응답 지연(ms), 틀린 응답, Select 안 함 | 아래 [통신 이상 흉내](#통신-이상-흉내-1). |
| S1F13 먼저 보내기 | 연결되자마자 통신 시작 요청(S1F13)을 보낸다. |

켜 둔 통신 이상(응답 지연, 틀린 응답, Select 안 함)은 접어 두어도 연결 칸에 주황색 칩으로 보인다. 켜 둔 것을 잊고 "왜 답이 늦지?" 하지 않게 하려는 것이다.

- 끊기면 "연결 중지"를 누를 때까지 스스로 다시 붙는다(Passive는 다시 기다리고, Active는 T5 뒤에 다시 접속한다).
- Passive에서 그 포트를 다른 프로그램이 쓰고 있으면 알리고, 비면 연다.
- 연결 설정, 마지막에 연 SMD, 칸 너비, 표의 열(너비·순서·숨김), 본문 보기(항목·글)는 `%LOCALAPPDATA%\NexaSimulator\layout.txt`에 기억한다(`--profile host`면 `layout-host.txt`). 이 파일이 없으면 0.4.x가 `%LOCALAPPDATA%\NexaEmulator\layout.txt`에 남긴 SECS 설정을 읽어 온다. 그 파일은 고치지 않는다.

### SMD(메시지 정의)

SMD는 메시지 정의를 모은 XML 파일(`.smd`)이다. 메시지마다 이름, Stream, Function, 방향, W 비트, 본문 구조와 값을 적는다.

- **파일:** 새로 만들기, 열기, 저장(Ctrl+S), 다른 이름으로 저장. 이 프로그램이 모르는 헤더 항목·속성·주석은 저장해도 남는다.
- **메시지:** + 단추로 빈 메시지를, "표준 메시지 넣기"로 자주 쓰는 표준 메시지를 넣는다(S1F1·F3·F13·F15·F17, S2F13·F15·F17·F31·F33·F35·F37·F41, S5F1·F3, S6F11, S10F1·F3과 그 응답. 36개). 본문 값은 예시이므로 고쳐 쓴다.
- **종류(Stream·Function):** "종류" 칸에서 이름이나 번호로 찾는다. "알람", "레시피", "S6F11"처럼 치면 맞는 것만 남고, ↑↓와 Enter로 고른다. 돋보기나 Ctrl+Space는 모두 보기, Esc는 되돌리기다.
  - 이름을 아는 종류를 고르면 W와 방향도 그 종류에 맞춘다. + 로 막 만든 빈 메시지면 이름과 설명도 채우고, 표준 메시지에 있는 종류면 본문 예시까지 넣는다.
  - 목록에 없는 종류는 번호로 적는다(`S99F1`, `99/1`. Stream 0~127, Function 0~255).
- **머리:** 이름, 종류, 방향, 설명, W, 자동 응답, 기록 안 함, 이 요청의 응답 지연(ms). 응답 지연은 이 요청에만 자동 응답을 늦추는 값이고, SMD의 `ReplyDelay` 항목에 적힌다(0이면 항목을 두지 않는다).

  | 방향 | 뜻 |
  | --- | --- |
  | `H->E` | 호스트가 보낸다. |
  | `H<-E` | 장비가 보낸다. |
  | `H<->E` | 양쪽이 보낸다. |

- **본문(항목):** 항목을 넣고, 복제하고, 위아래로 옮기고, 지운다. 고른 항목의 형식, 이름, 개수, 고정, 값을 고친다.
  - 형식: `L A B BOOLEAN U1 U2 U4 U8 I1 I2 I4 I8 F4 F8 J X`. `X`는 형식이 정해지지 않은 항목이고, 보낼 때는 글자(`A`)로 보낸다.
  - 값: 글자는 그대로, 숫자·`BOOLEAN`은 빈칸으로 나눠 적는다(`1 2 3`, `True False`). 바이트는 `0x00 0xFF`나 `0 255`.
  - 개수와 고정: 받은 메시지를 정의와 비교할 때 쓴다. 고정이면 개수가 꼭 같아야 하고, 아니면 그 개수까지다. 고정을 끈 리스트에 항목을 하나만 두면 그 항목이 되풀이되는 가변 리스트다.
  - 자리표시: 값에 적어 두면 보낼 때 값으로 바뀐다. 숫자 형식에도 쓸 수 있다.

    | 자리표시 | 보낼 때 |
    | --- | --- |
    | `{now}` | 지금 시각 `yyyyMMddHHmmss`(예: S2F18의 시각). |
    | `{now:형식}` | 그 형식의 시각. 예: `{now:yyMMddHHmmss}`, `{now:HH:mm:ss.fff}`. |
    | `{seq}` | 보낼 때마다 1씩 늘어나는 번호(예: S6F11의 DATAID). 프로그램을 켠 뒤 1부터 세고, 모든 메시지가 같은 번호를 이어 쓴다. |

    "글" 보기에는 자리표시가 지금 값으로 보인다. 글을 적용할 때 고치지 않은 자리는 자리표시로 남는다.
  - 값이 형식에 맞지 않으면 편집 칸 아래에 까닭이 나온다.
- **본문(글):** "글"을 누르면 본문을 글로 보고 고친다. 로그의 본문을 붙여 넣을 때 쓴다. "글을 본문에 적용"(Ctrl+Enter)을 누르거나, 다른 메시지를 고르거나, 보낼 때 적용한다.

  ```
  <L [3]
    DATAID=<U4 [1] 1>
    CEID=<U4 [1] 5000>
    <L [0]>
  >
  ```

  읽을 때는 이름(`이름=`)과 개수(`[3]`)를 빼도 되고, `<L,2`, 작은따옴표, `/* 주석 */`도 받는다.

  개수를 적었으면 내용과 맞는지 본다. `<L [3]`인데 항목이 2개거나 `<A [9] "LOT001">`처럼 다르면, 내용대로 적용하고 어디가 다른지 알린다(사양서나 로그에서 옮겨 적은 글이 앞뒤가 안 맞는 것이므로 어느 쪽이 맞는지 확인한다). `[1..20]`, `[0..n]` 같은 범위와 바이트 수로 적은 것(`<U4 [4] 1>`)은 맞는 것으로 본다. 한글이 든 글자는 로그마다 세는 법이 달라 보지 않는다.
- **SMD 검사(형식 검사):** 머리 줄의 "검사"는 정의가 앞뒤가 맞는지 본다. 사양서를 옮겨 적다가 틀리기 쉬운 곳이다. 찾은 것을 알림에 적고, 고칠 곳이 있는 첫 메시지를 골라 준다. SMD를 열 때도 고칠 곳이 있으면 알린다.

  | 찾는 것 | 예 |
  | --- | --- |
  | 리스트에 적힌 개수와 항목 수가 다르다 | `Count="3"`인데 항목이 2개. 다른 도구로 만들거나 손으로 고친 파일에서 나온다. 항목 하나가 되풀이되는 가변 리스트는 보지 않는다. |
  | 값이 개수와 맞지 않는다 | 고정 2개인데 값이 1개, 최대 4글자인데 6글자. 이대로 보내면 상대가 같은 SMD로 볼 때 다르다고 나온다. |
  | 값이 형식에 맞지 않는다 | `B`에 `zero`. |
  | 응답 메시지(짝수 Function)에 W가 켜져 있다 | |
  | 방향을 모른다 | `H->E`, `H<-E`, `H<->E`가 아닌 글. |
  | 같은 이름의 메시지가 여럿이다 | |
  | (알아 둘 것) W가 켜진 요청에 응답 정의가 없다, 응답 정의가 있는데 W가 꺼져 있다 | 자동 응답이 답을 찾지 못한다. |
  | (알아 둘 것) 가변 리스트에 항목이 둘 이상이다 | 항목 수가 꼭 같아야 하는 것으로 본다. 로그에서 만든 가변 리스트(`Repeat="True"`)는 빼고. |

  받은 메시지가 정의와 맞는지(형식, 길이, 리스트의 항목 수)는 아래 "주고받은 메시지"와 "로그 뷰어"가 본다.

### 보내기와 답하기

메시지를 고르고 "보내기"를 누른다(목록의 줄을 두 번 눌러도 된다). 단추 옆에 지금 보내면 어떻게 되는지가 적혀 있다. 키로도 보낸다: F5나 Ctrl+Enter, 목록에서는 Enter. 보낼 수 없으면 까닭이 아래 상태 줄에 나온다.

- **요청(홀수 Function):** 새 SystemBytes로 보낸다. W가 켜져 있으면 T3 동안 답을 기다리고, 받은 답(또는 시간 초과)을 알린다.
- **응답(짝수 Function):** 클라이언트가 보냈고 아직 답을 받지 못한 요청 가운데, 같은 Stream의 Function-1인 가장 최근 것에 답한다. 그런 요청이 없으면 보내지 않고 알린다.
- **Function 0(SxF0, 중단):** 같은 Stream의 요청에 중단으로 답한다. 본문 없이 보낸다.
- 방향이 지금 역할과 맞지 않는 메시지도 보낼 수는 있다. 맞지 않는다고 단추 옆에 적는다.

#### 단축키와 오른쪽 단추 메뉴

| 키 | 하는 일 | 듣는 곳 |
| --- | --- | --- |
| F1 | 도움말 | 어디서나 |
| F5, Ctrl+Enter | 고른 메시지 보내기 | 시뮬레이터 탭 어디서나(글 보기 안의 Ctrl+Enter는 "글을 본문에 적용") |
| Enter | 고른 메시지 보내기 | 메시지 목록 |
| Ctrl+R | 주고받은 메시지에서 고른 줄 다시 보내기 | 시뮬레이터 탭 어디서나 |
| Ctrl+F | 찾기 칸으로 가기 | 시뮬레이터 탭, 로그 뷰어 탭 |
| Ctrl+O, Ctrl+N | SMD 열기, 새 SMD | 시뮬레이터 탭 |
| Ctrl+S, Ctrl+Shift+S | SMD 저장, 다른 이름으로 저장 | 시뮬레이터 탭 |
| Ctrl+L | [로그로 보내기](#로그로-보내기)(로그 뷰어 탭에서는 연 로그로) | 어디서나 |
| Ctrl+M | 로그 변환(로그 뷰어 탭에서는 연 로그로) | 어디서나 |
| Delete | 고른 메시지 삭제(묻고 나서) | 메시지 목록 |
| Ctrl+D | 고른 메시지 복사 / 고른 항목 복제 | 메시지 목록 / 본문 항목 |
| F2, Enter, 두 번 누르기 | 고른 항목의 값 칸으로 가기(리스트는 이름 칸) | 본문 항목 |
| Insert | 고른 항목 아래에 항목 추가 | 본문 항목 |
| Alt+↑, Alt+↓ | 고른 항목을 위·아래로 | 본문 항목 |
| Delete | 고른 항목 삭제 | 본문 항목 |
| F5 | 고른 시나리오 실행, 중지 | 시나리오 탭 어디서나 |
| Ctrl+N, Ctrl+O, Ctrl+S | 새 시나리오, 시나리오 열기, 시나리오 저장 | 시나리오 탭 |
| Ctrl+D | 고른 단계 복제 / 고른 시나리오 복사 | 단계 목록 / 시나리오 목록 |
| Alt+↑, Alt+↓ | 고른 단계를 위·아래로(되풀이 안팎으로도) | 단계 목록 |
| Delete | 고른 단계 삭제 / 고른 시나리오 삭제(묻고 나서) | 단계 목록 / 시나리오 목록 |

- 메시지 목록은 Ctrl·Shift를 누른 채 눌러 여러 줄을 고른다. 고른 줄을 한 번에 복사하거나 삭제한다(삭제는 개수와 이름을 보이고 한 번 묻는다). 편집 칸에는 처음 고른 메시지가 보인다.
- 메시지 목록과 본문 항목에서 마우스 오른쪽 단추를 누르면 같은 일이 메뉴로 나온다. 본문 항목 메뉴: 값 바꾸기, 이름 바꾸기, 형식 바꾸기, 항목 추가, 복제, 위로, 아래로, 삭제. 고르지 않은 줄에서 누르면 그 줄을 고르고 연다.
- 글 칸 안에서 누른 Delete·Enter는 글 칸의 키로 남는다.

#### 자동 응답

| 고르는 것 | 받은 요청(W)에 |
| --- | --- |
| 정의가 있으면 모두 | SMD에서 같은 Stream, Function+1, 이 역할이 보내는 방향인 정의를 찾아 그 값으로 답한다. 정의가 없어도 S1F1과 S1F13에는 기본 답을 한다. |
| 자동 응답을 켠 메시지만 | 그 요청의 정의에 "자동 응답"이 켜져 있을 때만 위와 같이 답한다. |
| 하지 않음 | 답하지 않는다. 응답 메시지를 골라 손으로 보낸다. |

자동으로 답하지 않은 요청에는 응답 메시지를 골라 손으로 답한다. 답하지 않으면 클라이언트 쪽에서 T3 시간 초과가 된다(일부러 시간 초과를 볼 때 쓴다).

#### 통신 이상 흉내

클라이언트가 늦은 응답, 틀린 응답, 끊긴 연결, Select가 없는 연결을 어떻게 다루는지 볼 때 쓴다.

- **응답 지연(ms):** 자동 응답을 그만큼 늦춘다. 클라이언트의 T3보다 길게 적으면 클라이언트는 T3 시간 초과를 보고, 늦은 응답은 그 뒤에 나간다. 연결 중에 바꿔도 다음 응답부터 든다. 손으로 보내는 메시지는 늦추지 않는다.
- **메시지마다 다른 응답 지연:** 메시지 머리의 "이 요청의 응답 지연". 그 요청에만 자동 응답을 늦춘다. 연결 설정의 응답 지연에 더한다.
- **틀린 응답:** 자동 응답을 일부러 틀리게 보낸다. 연결 중에 바꿔도 다음 응답부터 든다. 손으로 보내는 메시지는 바꾸지 않는다.

  | 고르는 것 | 보내는 것 |
  | --- | --- |
  | 틀린 SystemBytes | 응답을 요청의 SystemBytes+1로 보낸다. 클라이언트는 자기 요청의 답으로 보지 않아 T3 시간 초과가 된다. |
  | S9F1, S9F3, S9F5, S9F7, S9F11 | 응답 대신 그 S9 메시지를 보낸다. 본문은 요청의 머리 10바이트다(`<B [10]>`). |

- **Select 안 함:** 다음 연결부터 TCP만 붙이고 Select를 하지 않는다. Passive면 클라이언트의 Select 요청에 답하지 않아 클라이언트가 T6을 보고, Active면 Select 요청을 보내지 않아 클라이언트가 T7을 본다. 상대가 끊지 않으면 이쪽 T7의 두 배 뒤에 이쪽에서 끊고 다시 붙는다. 그동안 상태는 "연결 중"이다.
- **끊기:** 상태 옆의 단추. 지금 연결을 끊는다. 멈춘 것이 아니라서 Passive는 다시 기다리고 Active는 T5 뒤에 다시 접속한다.
- **답하지 않기:** 자동 응답을 "자동 응답을 켠 메시지만"으로 두고 그 요청의 "자동 응답"을 끄면, 그 요청에만 답하지 않는다.

### 주고받은 메시지

창 아래에 오간 메시지가 쌓인다: 시각, 방향(보냄·받음), SxFy, 이름, SystemBytes, SMD와 비교한 결과, 본문. 줄을 고르면 오른쪽에 본문이 항목 이름과 함께 나온다.

| SMD와 비교 | 뜻 |
| --- | --- |
| 맞음 | 그 방향의 같은 SxFy 정의와 구조(형식, 길이, 항목 수)가 맞다. 값은 로그 뷰어에서 "값도 비교"를 켰을 때만 본다. |
| 다름 N | 정의와 다른 곳이 N군데다(형식이 다르다, 길이가 다르다, 리스트의 항목 수가 다르다). 줄을 고르면 본문 위에 다른 점이 나온다. |
| 정의 없음 | SMD에 그 메시지가 없다. |
| 읽지 못함 | 본문을 풀지 못했다. |

- **형식이 다른 메시지 알림:** 정의와 다른 메시지를 주고받으면 창 위에 알림이 뜬다(어느 메시지가 어디가 다른지). 같은 SxFy는 연결을 시작한 뒤 한 번만 알리고, 목록 위의 "보냄 N · 받음 N" 옆에 주황색 "형식 다름 N"으로 센다.
- 같은 내용을 기록 파일 `secs-yyyyMMdd.log`에도 남긴다. 목록 위에 파일 이름이 나오고(마우스를 올리면 전체 경로), 옆의 폴더 단추로 그 폴더를 연다. 이 파일은 로그 뷰어가 그대로 읽는다.
- 기록 폴더는 `%LOCALAPPDATA%\NexaSimulator\logs`이고 14일치를 둔다. 그보다 오래된 `secs-*.log`는 지운다.
- **다시 보내기:** 목록에서 줄을 고르고 "다시 보내기"를 누르면 그 메시지를 그대로 다시 보낸다. 받은 메시지도 이쪽에서 보낸다(클라이언트가 보낸 요청을 되돌려 보내 볼 때).
- **SMD에 넣기:** "SMD에 넣기"는 고른 메시지를 SMD의 새 정의로 넣는다. 이름과 값은 확인해서 고친다.
- "기록 안 함"을 켠 메시지는 목록과 파일에 남기지 않는다(자주 오가는 확인 메시지).
- 목록에는 5,000줄까지만 둔다. 파일에는 모두 남는다.
- **시나리오로:** 줄을 여러 개 고르고(Ctrl·Shift) "시나리오로"를 누르면 그 주고받기가 새 시나리오가 된다. 아래 [시나리오 탭](#시나리오-탭).
- "로그 뷰어로"를 누르면 이 목록을 로그 뷰어 탭으로 보낸다(찾기, SMD 만들기).

### 시나리오 탭

메시지를 정해 둔 순서로 저절로 주고받게 한다. 파일은 콘솔이 쓰는 것과 같은 `*.scenario.yaml`이다(적는 법은 아래 [시나리오](#시나리오)). 화면에서 만든 것을 콘솔로 돌릴 수 있고, 거꾸로도 된다.

위에는 폴더 하나의 시나리오 목록(이름, 시작, 상태)이, 아래에는 고른 시나리오의 단계가 나온다. 처음에는 `%LOCALAPPDATA%\NexaSimulator\scenarios`를 쓴다. "시나리오 열기"로 다른 폴더의 파일을 고르면 그 폴더로 바뀌고, 다음에 열 때도 그 폴더다.

- **단계:** "보내기 추가", "받기 추가", "쉬기 추가"로 넣고, 이어진 단계를 골라 "되풀이로 묶기"를 누른다. 단계를 고르면 오른쪽에서 메시지, 답, 기다리는 시간, 바꿔 보낼 값을 정한다. 값 칸을 비우면 SMD의 값이 나간다. 값 칸 오른쪽의 ↓ 단추로 앞 단계에서 받은 값을 골라 넣는다.
- **시작:** 직접 실행, 연결될 때마다, 첫 메시지를 받을 때마다, 일정 간격마다. "자동 시작"을 끄면 "실행"을 누를 때만 돈다.
- **결과:** 도는 동안 단계마다 진행과 결과가 나온다. 실패하면 그 단계에 까닭이 나오고 시나리오는 거기서 끝난다.
- **검사:** SMD에 없는 메시지나 항목을 쓰면 그 단계와 목록에 "확인 필요"가 나오고, 고칠 때까지 돌지 않는다. SMD를 고치면 다시 본다.
- 고친 내용은 저장하지 않아도 바로 쓰인다. 돌고 있는 시나리오는 시작할 때의 단계로 끝까지 돈다. 저장하지 않고 닫으면 묻는다.
- 저절로 시작하는 시나리오를 복사하면 사본은 "자동 시작"이 꺼져 있다(같은 메시지가 두 번 나가지 않게).
- 손으로 적은 주석(`#`)은 화면에서 저장하면 지워진다. 저장하기 전에 묻는다.

**주고받은 메시지로 만들기:** 시뮬레이터 탭의 "주고받은 메시지"에서 줄을 고르고 "시나리오로"를 누른다.

- 이쪽이 보낸 요청은 "보내기", 받은 요청은 "받기" 단계가 된다. 답은 따로 고르지 않아도 그 요청의 단계에 들어간다.
- SMD와 다른 값은 바꿔 보낼 값으로 적는다. 메시지 사이가 100ms 이상이면 쉬는 시간도 적는다.
- 보낼 메시지의 정의가 SMD에 없으면 "SMD에 넣기"와 같이 새 정의로 넣는다.
- 시작은 "직접 실행"이다. 확인하고 바꾼다.

### 로그 뷰어

로그 파일을 열어 메시지 단위로 본다. "로그 열기"를 누르거나 파일을 창에 끌어다 놓는다.

- **형식:** 파일을 열면 쓸 수 있는 형식마다 읽어 보고 가장 많이 알아낸 형식을 고른다. 고른 형식이 "로그 형식"에 나오고, 바꾸면 그 형식으로 다시 읽는다.
- **로그를 남긴 쪽:** 로그의 보냄·받음이 장비 기준인지 호스트 기준인지 고른다. SMD의 방향과 맞출 때 쓴다.
- **찾기:** SxFy, 이름, 본문의 글. 낱말을 띄어 쓰면 모두 맞는 줄만 보인다. "SMD와 다른 것만"은 다름·정의 없음·읽지 못함만 남긴다.
- **비교:** 시뮬레이터 탭에 열어 둔 SMD와 비교한다. SMD를 고치면 다시 비교한다.
- **적힌 개수:** 로그에 적힌 개수와 본문이 다르면(`<L [3]`인데 항목이 2개) SMD가 없어도 "다름"으로 보이고, 다른 점에 그 자리가 나온다. 아래 요약 줄에 "적힌 개수와 내용이 다름 N"으로 센다. 로그를 남긴 프로그램이 개수를 잘못 적었거나 로그가 잘린 것이다.
- **값도 비교:** 켜면 정의에 적힌 값과도 견준다(예: 응답의 ACK가 0인지). 값이 비었거나 자리표시인 항목, 되풀이되는 리스트 안의 항목은 보지 않는다. 같은 SxFy의 정의가 여럿이면(S2F41 START와 STOP) 값까지 맞는 정의를 고른다.
- **응답:** 요청과 응답을 짝지어 "응답" 칸에 걸린 시간을 보인다. 응답을 바란 요청(W)에 응답이 없으면 "답 없음", 요청이 없는 응답은 "요청 없음"이다. 줄을 고르면 본문 아래에 짝이 된 메시지도 나온다. "짝 없는 것만"은 그 두 가지만 남긴다. 아래 요약 줄에 쌍의 수, 답 없는 요청 수, 가장 느린 응답이 나온다.
  - SystemBytes가 있으면 그 번호로 맞추고, 없으면 같은 Stream의 Function+1을 차례로 맞춘다. 같은 쪽이 보낸 메시지는 응답으로 보지 않는다. SxF0(중단)은 그 Stream의 요청에 대한 응답이다.
  - 걸린 시간은 로그의 시각으로 잰다. `HH:mm:ss.fff`, 날짜가 붙은 것, 숫자만 붙여 쓴 것(`HHmmssfff`, `yyyyMMddHHmmssfff`)을 읽는다. 읽지 못하면 "짝 있음"만 보인다.
- **보이는 모양:** 숫자만 붙여 쓴 시각은 끊어서 보인다(`221530123` → `22:15:30.123`). 찾기는 어느 쪽으로 적어도 된다. 방향은 화살표와 색(보냄 ↑ 파랑, 받음 ↓ 초록)으로, 비교 결과는 색 알약(맞음 초록, 다름 주황, 읽지 못함 빨강, 정의 없음 회색)으로 보인다. 거르기("SMD와 다른 것만", "짝 없는 것만", "값도 비교")는 눌러서 켜고 끄는 칩이다.
- **파일 인코딩:** UTF-8이 아니면 코드 페이지 949로 읽는다. 다른 프로그램이 쓰고 있는 파일도 연다.

#### 업체마다 다른 로그

읽은 로그는 모두 같은 모양(시각, 방향, SxFy, W, SystemBytes, 본문)으로 바꿔서 쓴다. 뷰어, 비교, SMD 만들기는 그 모양만 본다. 다른 것은 읽는 부분뿐이다.

- **자동 형식:** 설정 없이 읽는다. 줄에 `S6F11` 같은 표기가 있으면 메시지의 시작으로 보고, 같은 줄이나 다음 줄부터 이어지는 `<…>`를 본문으로 읽는다. 방향(`SEND`/`RECV`, `송신`/`수신`, `→`/`←` 등), 시각, SystemBytes는 그 줄에서 찾는다. 그 줄 다음에 같은 메시지의 SML 머리(`'S6F11'W`)가 또 나오면 한 건으로 읽는다.
- **형식 파일:** 첫 줄이 다르게 생긴 로그는 JSON 파일 하나로 더한다. 코드를 고치지 않는다. `%LOCALAPPDATA%\NexaSimulator\log-formats` 폴더에 `*.json`으로 두면 다음에 창을 열 때 "로그 형식"에 나온다. 0.4.x의 폴더(`%LOCALAPPDATA%\NexaEmulator\secs\log-formats`)에 둔 파일도 읽는다. 예제는 `samples\secs\log-formats\example-vendor.json`이다.

  ```json
  {
    "name": "예제 업체",
    "header": "^\\[(?<time>\\d+)\\] (?<dir>\\S+) Stream=(?<s>\\d+) Function=(?<f>\\d+) Wbit=(?:(?<w>1)|0) TxID=(?<sb>\\d+)",
    "sent": "^EQ",
    "received": "^HOST",
    "bodyPrefix": "^\\[\\d+\\]",
    "systemBytesHex": false
  }
  ```

  | 항목 | 내용 |
  | --- | --- |
  | `name` | 화면에 보일 이름. |
  | `header` | 메시지가 시작하는 줄의 정규식. 이름 붙은 그룹 `s`(Stream)와 `f`(Function)는 꼭 있어야 한다. `w`(W 비트), `time`, `dir`(방향 글자), `sb`(SystemBytes)는 선택이다. |
  | `sent`, `received` | 보냄·받음을 뜻하는 글의 정규식. `dir` 그룹이 있으면 그 글에서, 없으면 줄 전체에서 찾는다. |
  | `bodyPrefix` | 본문 줄마다 앞에 붙는 글(시각 등)의 정규식. 읽기 전에 지운다. |
  | `systemBytesHex` | SystemBytes가 10진수면 `false`. 기본은 16진수다. |

- **읽지 못하는 것:** 본문이 `<…>` 표기가 아닌 로그(바이트 덤프만 있는 로그, 본문이 XML인 로그). 본문이 잘리거나 가려진 메시지는 "읽지 못함"으로 표시한다.

### 로그로 보내기

메시지 로그를 넣으면 형식을 확인하고 바로 보낸다. SMD에 넣지 않아도 되고, SMD가 없어도 된다. "보내기" 옆의 "로그로 보내기…"(Ctrl+L)로 연다. 로그 뷰어의 같은 단추는 연 로그를 채운 채 연다. 이 창을 띄워 둔 채 메인 창의 "주고받은 메시지"를 볼 수 있다.

1. 왼쪽에 로그 글을 붙여 넣거나, 파일을 열거나 끌어다 놓는다. 글을 고치면 바로 다시 확인한다. 값을 바꿔 보낼 때도 여기서 고친다.
2. 오른쪽에 로그의 메시지가 차례로 나온다. "형식" 칸이 확인한 결과다. 줄을 고르면 아래에 다른 곳과 본문이 나온다.
3. "보내기"(F5, Ctrl+Enter)가 켜 둔 메시지를 로그 순서대로 보낸다. 줄을 고르고 Enter를 누르면 그 줄만 보낸다. 연결하지 않았으면 이 창의 "연결 시작"이 메인 창의 설정으로 연결한다.

| 형식 | 뜻 | 미리 선택 |
| --- | --- | --- |
| 맞음 | SMD 정의와 구조가 같다. | 한다 |
| 정의 없음, SMD 없음 | 견줄 정의가 없다. 본문을 읽었고 로그에 적힌 개수와 맞다. | 한다 |
| 다름 N | SMD 정의나 로그에 적힌 개수와 다르다. 한글처럼 A 항목에 담지 못하는 글자가 있어도 다름이다(`?`로 나간다). | 하지 않는다. 켜면 그대로 보낸다 |
| 읽지 못함 | 본문이 잘렸거나 가려졌다. | 보낼 수 없다 |

- 이쪽이 보낸 요청만 미리 선택한다. 상대가 보낸 것과 응답은 켜야 나간다. 방향이 반대로 보이면 "로그를 남긴 쪽"을 바꾼다. 메시지를 하나만 넣으면 방향과 관계없이 선택한다.
- W 비트가 있는 요청은 답을 받거나 T3이 지난 뒤에 다음 메시지를 보낸다. 로그의 시간 간격은 따르지 않는다.
- "결과" 칸: 받은 답과 걸린 시간, 보냄, 답 없음(요청은 나갔다), 보내지 못함(마우스를 올리면 까닭). 연결이 끊기면 거기서 멈춘다. "중지"는 남은 것을 보내지 않는다.
- SystemBytes는 로그의 번호를 쓰지 않고 새로 매긴다.

### 로그로 SMD 만들기

메시지 목록 아래의 "로그 변환…"(Ctrl+M)이 메시지 변환 창을 띄운다. 로그 뷰어의 "SMD 만들기…"는 연 로그를 채운 채 같은 창을 띄운다.

1. 왼쪽에 로그 글을 붙여 넣거나, 파일을 열거나 끌어다 놓는다. 붙여 넣은 글은 고칠 수 있고, 고치면 바로 다시 읽는다. 긴 파일은 앞부분만 보이지만 변환은 전체를 한다.
2. 오른쪽에 만들 메시지가 나온다. "지금 SMD" 칸은 열어 둔 SMD에 같은 것이 있는지다: 없음, 있음, 구조 다름. "있음"은 골라 두지 않는다. 줄을 고르면 아래에 본문이 보인다. 빈칸 키는 고른 줄을 한꺼번에 켜고 끈다.
3. "지금 SMD에 추가"는 고른 것을 열어 둔 SMD 끝에 넣고(이름이 겹치면 `_2`), "새 SMD로 열기"는 고른 것만으로 새 SMD를 연다. 저장은 직접 한다.

만드는 규칙:

- 같은 방향의 같은 SxFy는 구조가 맞으면 정의 하나로 합친다.
- 개수가 달랐던 리스트는 항목이 되풀이되는 가변 리스트로, 길이가 달랐던 값은 가장 긴 길이의 가변 항목으로 적는다. 가변 리스트에도 처음 본 항목을 모두 적고(`Repeat="True"`, 이 프로그램이 더한 속성), 비교할 때는 항목 수를 보지 않는다.
- 구조가 달라 합칠 수 없으면 이름에 `_2`, `_3`을 붙여 따로 적고, 그렇게 한 메시지를 알린다.
- 방향은 "로그를 남긴 쪽"으로 정한다. 로그에 방향이 없으면 `H<->E`다.
- 메시지 이름과 항목 이름은 보통 로그에 없다. 열어 둔 SMD에 구조가 맞는 정의가 있으면 거기서 이름을 가져온다. 없으면 메시지 이름은 `S6F11`처럼, 설명은 종류의 이름("이벤트 리포트")으로 적고 항목 이름은 비워 둔다.
- 값은 로그에서 처음 본 것을 적는다. 고치지 않고 보내면 그 메시지가 그대로 나간다. 리스트가 비어 있던 메시지만 다르다: 다음에 본 항목을 적는다.
- 읽지 못한 메시지는 빼고 알린다.

**창 없이 만들기:** 콘솔 실행 파일의 `--smd-from-log`가 같은 일을 하고 SMD 파일로 쓴다. 로그가 여러 개이거나 스크립트로 돌릴 때 쓴다.

```powershell
.\NexaSimulator.Console.exe --smd-from-log C:\logs\equipment.log                        # 로그 옆에 equipment.smd
.\NexaSimulator.Console.exe --smd-from-log C:\logs\host.log --out EQ01.smd --log-writer host
.\NexaSimulator.Console.exe --smd-from-log C:\logs\equipment.log --names EQ01.smd --out EQ01-new.smd
```

| 옵션 | 내용 |
| --- | --- |
| `--out 파일.smd` | 만들 파일. 없으면 로그 옆에 같은 이름의 `.smd`. 있는 파일은 덮어쓰지 않고 종료 코드 2로 끝난다. |
| `--log-format 이름` | 로그 형식을 이름으로 고른다. 없으면 가장 잘 읽히는 형식을 고른다. |
| `--log-writer host` | 로그를 남긴 쪽이 호스트일 때. 기본은 장비다. |
| `--names 기존.smd` | 메시지와 항목 이름을 가져올 SMD. |
| `--formats 폴더` | 형식 파일(`*.json`)이 있는 폴더. 사용자 폴더(`%LOCALAPPDATA%\NexaSimulator\log-formats`)와 프로그램 옆 예제 폴더보다 먼저 본다. |

메시지를 하나도 찾지 못하거나 로그·형식을 읽지 못하면 종료 코드 2다. 만든 SMD에 고칠 곳(`SMD 검사`)이 있으면 같이 적는다.

### 창 없이 띄우기(simulator.yaml)

화면이 필요 없으면 설정 파일(`.yaml`)에 `secs:`를 적고 콘솔 실행 파일(`NexaSimulator.Console.exe`)로 띄운다. 화면의 연결 설정과 같은 값을 적는다. PLC 에뮬레이터의 `emulator.yaml`과는 다른 파일이다. 화면(`NexaSimulator.exe`)은 이 파일을 읽지도 쓰지도 않는다.

```yaml
secs:
  - name: EQ01
    role: equipment        # equipment(장비) 또는 host(호스트)
    mode: passive          # passive(포트를 열고 기다림) 또는 active(접속함)
    address: 127.0.0.1     # passive면 받을 주소, active면 상대 주소
    port: 5000
    deviceId: 0
    smdFile: example.smd   # 설정 파일 폴더 기준
    # scenarioFolder: scenarios   # 저절로 돌릴 시나리오. 아래 "시나리오"

logs:                      # 없어도 된다
  folder: logs             # 기록 폴더(설정 파일 폴더 기준). 없으면 %LOCALAPPDATA%\NexaSimulator\logs
  keepDays: 14             # 이보다 오래된 기록 파일은 지운다. 0이면 지우지 않는다
# remote:                  # 원격 제어. 아래 "원격 제어로 보내기"
#   port: 8791
```

```powershell
.\NexaSimulator.Console.exe samples\secs\simulator.yaml            # Ctrl+C로 끝낸다
.\NexaSimulator.Console.exe samples\secs\simulator.yaml --check    # 띄우지 않고 검사한다(--strict면 경고도 실패)
.\NexaSimulator.Console.exe samples\secs\simulator.yaml -v         # 오간 메시지를 모두 적는다
```

| 항목 | 기본값 | 내용 |
| --- | --- | --- |
| `name` | `SECS` | 콘솔 줄과 기록 파일 이름에 쓴다. 연결끼리 달라야 한다. |
| `role` | `equipment` | 맡을 쪽. `equipment` 또는 `host`. |
| `mode` | `passive` | `passive` 또는 `active`. 클라이언트와 반대로 적는다. |
| `address`, `port` | `127.0.0.1`, `5000` | passive면 받을 주소와 포트(모든 주소는 `0.0.0.0`), active면 상대 주소와 포트. |
| `deviceId` | `0` | 0~32767. 클라이언트와 같아야 한다. |
| `smdFile` | 없음 | 메시지 정의 파일. 없으면 정의 없이 띄운다(S1F1과 S1F13에만 답한다). |
| `autoReply` | `all` | `all`(응답 정의가 있으면 모두), `marked`(자동 응답을 켠 메시지만), `off`(답하지 않음). |
| `t3`, `t5`, `t6`, `t7`, `t8` | 45, 10, 5, 10, 5 | 초. |
| `linkTest` | `30` | 링크 테스트 간격(초). 0이면 보내지 않는다. |
| `sendS1F13` | `false` | 연결되자마자 S1F13을 먼저 보낸다. |
| `scenarioFolder` | 없음 | 시나리오 파일(`*.scenario.yaml`)이 있는 폴더(설정 파일 폴더 기준). 아래 폴더는 보지 않는다. |
| `enabled` | `true` | `false`면 띄우지 않는다. |

- **하는 일:** 받은 요청에 SMD의 응답 정의로 답한다(요청마다 적어 둔 응답 지연도 지킨다). 끊기면 끝낼 때까지 스스로 다시 붙는다.
- **콘솔 줄:** 연결 상태(기다린다, 연결되었다, 끊겼다)를 적는다. 받거나 보낸 메시지의 형식(형식, 길이, 리스트의 항목 수)이 SMD 정의와 다르면 경고로 적는다. `-v`면 오간 메시지를 모두 적는다.
- **기록 파일:** 오간 메시지를 기록 폴더(`logs.folder`)의 `secs-이름-yyyyMMdd.log`에 남긴다. 화면의 로그 뷰어로 열 수 있다. `logs.enabled: false`면 남기지 않는다.
- **검사(`--check`):** SMD 파일을 읽어 본다(없거나 못 읽으면 오류, 고칠 곳은 경고). 포트를 여는 연결끼리 포트가 겹치면 오류, 원격 제어 포트와 겹치면 경고로 적는다. 시나리오의 메시지 이름, 답, 바꿀 값이 SMD에 맞는지도 본다.
- **종료 코드:** 0 정상, 1 인자 오류, 2 설정·SMD·기대 파일 오류, 3 띄우지 못한 연결이 있다, 4 기대 시험이나 `--run`의 시나리오가 실패했다, 8 끝까지 보기 전에 멈췄다, 9 결과 파일을 쓰지 못했다. SMD를 읽지 못했거나 시나리오에 고칠 곳이 있는 연결은 띄우지 않는다.
- **아직 없는 것:** 통신 이상 흉내(틀린 응답, Select 안 함)는 화면에서만 된다. Windows 서비스로 설치하는 것과 MCP 서버는 PLC 에뮬레이터에만 있다.

#### 원격 제어로 보내기

원격 제어를 켜면(`remote:` 또는 `--remote 포트`) 창 없이 띄운 연결로 메시지를 보내고, 오간 메시지를 읽는다. 스크립트로 이벤트(S6F11)나 알람(S5F1)을 보낼 때 쓴다. 127.0.0.1에서만 받는다. 기본 포트는 8791이다(PLC 에뮬레이터의 8790과 같이 띄워도 겹치지 않는다).

```powershell
.\NexaSimulator.Console.exe samples\secs\simulator.yaml --remote 8791
```

| 경로 | 내용 |
| --- | --- |
| `GET /api`, `/api/health`, `/api/status` | 경로 목록, 살아 있는지, 제품 버전과 연결 요약 |
| `GET /api/secs`, `/api/secs/{연결}` | 띄운 연결: 역할·방식·주소, 연결 여부와 상태 글, 정의 수, 보낸·받은·형식이 다른 메시지 수 |
| `GET /api/secs/{연결}/definitions` | SMD의 메시지 정의(이름, SxFy, 방향, W). 보낼 때 이 이름을 쓴다 |
| `GET /api/secs/{연결}/messages` | 오간 메시지(번호, 시각, 방향, SxFy, 정의 이름, 본문 글, 정의와 다른 점). `?since=번호` 뒤의 것부터, `?max=개수`(기본 50, 1~500). 끝의 `next`를 다음 `since`로 쓴다 |
| `POST /api/secs/{연결}/send` | 메시지를 보낸다 |

```powershell
$api = "http://127.0.0.1:8791/api/secs/EQ01"
Invoke-RestMethod $api                                  # 연결 상태
Invoke-RestMethod "$api/definitions"                    # SMD의 메시지 이름
Invoke-RestMethod "$api/send" -Method Post -ContentType application/json -Body '{"message": "S6F11_LotStarted"}'
Invoke-RestMethod "$api/send" -Method Post -ContentType application/json -Body '{"stream": 5, "function": 1, "body": "<L [3] <B 0x80> <U4 1001> <A \"OVER TEMP\">>"}'
Invoke-RestMethod "$api/messages?since=0&max=20"        # 오간 메시지
```

| 본문 항목 | 내용 |
| --- | --- |
| `message` | SMD의 메시지 이름. Stream, Function, W, 본문을 그 정의에서 가져온다(값의 자리표시도 채운다). |
| `stream`, `function` | `message` 없이 보낼 때. |
| `wait` | 답을 기다릴지. 적지 않으면 정의의 W, 정의 없이 보낼 때는 요청(홀수 Function)이면 기다린다. |
| `body` | 본문 글(화면의 "글" 보기와 같은 표기). 주면 정의의 본문 대신 이것을 보낸다. 빈 글이면 본문 없이 보낸다. |

- 요청(W)이면 답을 기다려 `reply`(SxFy와 본문 글)로 돌려준다. 답을 기다리지 않으면 `reply`는 null이다.
- 붙어 있지 않거나, 응답(짝수 Function)을 보내는데 답할 요청이 와 있지 않으면 409. T3 안에 답이 없으면 504. SMD에 없는 이름은 404, 읽지 못하는 본문 글은 400.
- `remote.token`(16자 이상)을 정하면 모든 요청에 `Authorization: Bearer 토큰`(또는 `X-Api-Token: 토큰`)이 있어야 한다. 없거나 틀리면 401.

#### 시나리오

메시지를 정해 둔 순서로 저절로 주고받게 한다. 화면에서 만들고 돌리는 법은 위의 [시나리오 탭](#시나리오-탭)에 있다. "시작 명령을 받으면 답하고, 0.5초 뒤 LOT 시작 이벤트를 보내고, 웨이퍼마다 이벤트를 되풀이해 보낸다" 같은 장비 노릇을 파일 하나로 적는다. `scenarioFolder`의 `*.scenario.yaml`마다 시나리오 하나다.

```yaml
name: LOT 진행
start: received                    # 첫 단계의 메시지를 받으면 시작한다
steps:
  - receive: S2F41_Start
    answer: S2F42_HostCommandAck   # 자동 응답 대신 보낼 답
    set: { HCACK: 4 }              # 보낼 값만 바꾼다. SMD는 그대로다
  - delay: 500ms
  - send: S6F11_LotStarted
    set: { LOTID: "{received:S2F41_Start/LOTID}" }   # 시작 명령으로 받은 LOTID를 그대로
    reply: S6F12
  - repeat: 3                      # 0이면 멈출 때까지
    steps:
      - send: S6F11_LotEnded
        set: { DATAID: "{n}", LOTID: "LOT{n:000}" }   # {n}은 되풀이 번호
        reply: S6F12
      - delay: 200ms
```

| `start` | 시작하는 때 |
| --- | --- |
| `manual`(기본) | 저절로 시작하지 않는다. `--run`으로 돌린다. |
| `connected` | 연결될 때마다. |
| `received` | 첫 단계(`receive`)의 메시지를 받을 때마다. |
| `every 10s` | 연결되어 있는 동안 10초마다(100ms 이상). 첫 번째는 연결되고 10초 뒤다. |

단계는 기대 시험의 `secs:` 단계(아래 표)와 같은 말을 쓰고, 다음을 더 쓴다. 기대 파일에서도 쓸 수 있다.

| 항목 | 내용 |
| --- | --- |
| `answer` | `receive`로 받은 요청에 보낼 답: SMD의 이름. 자동 응답보다 먼저다(`autoReply: off`여도 답한다). 적지 않으면 평소처럼 자동 응답이 답한다. |
| `set` | `send`나 `answer`로 보낼 값을 바꾼다: 항목 이름과 값. 같은 이름이 여럿이면 자리까지 적는다(`--check`가 자리를 알려 준다). 값에 `{n}`(되풀이 번호, `{n:000}`은 세 자리), `{now}`, `{seq}`, 앞에서 받은 값 `{received:메시지/항목}`을 쓸 수 있다. |
| `repeat`, `steps` | `steps`를 `repeat`번 되풀이한다. `0`이면 멈출 때까지. 다섯 겹까지 넣을 수 있다. |
| `within: 0` | `receive`나 `wait`를 제한 없이 기다린다. |

```powershell
.\NexaSimulator.Console.exe samples\secs\simulator.yaml                                 # 때가 되면 저절로 돈다
.\NexaSimulator.Console.exe samples\secs\simulator.yaml --run "연결 확인" --seconds 60   # 붙은 뒤 한 번 돌리고 끝낸다
```

- 여러 시나리오가 같이 돌 수 있다. 같은 시나리오는 한 번에 하나만 돈다. 도는 중에 다시 시작할 때가 되면 건너뛰고 콘솔에 적는다.
- 한 단계가 실패하면(답이 다르다, 제한 시간 안에 받지 못했다 등) 그 시나리오는 거기서 끝난다. 저절로 시작하는 시나리오는 다음 때에 다시 돈다.
- 저절로 시작한 시나리오는 연결이 끊기면 멈춘다.
- `enabled: false`면 저절로 시작하지 않는다. `--run`으로는 돌릴 수 있다.
- `--run`은 이름(또는 확장자를 뺀 파일 이름)으로 고른 시나리오만 돌린다. 저절로 시작하는 것은 돌지 않는다. 끝까지 하면 종료 코드 0, 실패하거나 `--seconds` 안에 끝나지 않으면 4다.
- 콘솔에는 시작, 끝, 실패한 단계와 까닭을 적는다. `-v`나 `--run`이면 끝낸 단계도 적는다.
- 받은 값에 따라 길을 나누는 것은 아직 없다.

받은 값을 보낼 메시지에 옮기려면 `set`의 값에 `{received:메시지/항목}`을 적는다. 시작 명령으로 받은 LOTID를 LOT 시작 이벤트에 그대로 넣는 예:

```yaml
  - receive: S2F41_Start
    answer: S2F42_HostCommandAck
  - send: S6F11_LotStarted
    set: { LOTID: "{received:S2F41_Start/LOTID}" }
```

- 메시지는 같은 실행의 앞 단계에서 `receive`나 `reply`에 적은 SMD의 이름이다. 번호(`S2F41`)로 받은 것은 항목을 알 수 없어서 쓸 수 없다. 그 단계의 `answer`에는 지금 받은 요청의 값도 쓸 수 있다.
- 항목은 `set`과 같이 이름이나 자리로 적는다. S2F41의 CPNAME·CPVAL처럼 이름과 값이 짝인 것은 그 이름(`LOTID`)으로 적는다. 짝의 차례가 정의와 달라도 맞는 값을 찾는다(메시지가 정의의 형식과 길이에는 맞아야 한다).
- 앞뒤에 글자를 붙일 수 있다(`"{received:S2F41_Start/LOTID}-{n:00}"`). 같은 메시지를 여러 번 받았으면 마지막 값이다.
- 앞에서 받지 않는 메시지나 없는 항목을 적으면 `--check`와 화면이 알린다. 돌 때 값이 없거나 보낼 항목의 형식에 맞지 않으면 그 단계가 실패한다.

#### 기대 시험으로 SECS 돌리기

클라이언트와 SECS로 주고받는 순서를 자동으로 확인할 때 쓴다. 기대 파일에 `secs:` 단계를 적고 `--expect`로 돌리면, 단계를 차례로 하고 통과·실패를 종료 코드(0 통과, 4 실패)와 결과 파일(`--report`, JUnit XML 또는 `.trx`)로 낸다. 기대 파일 이름에 `*`를 쓰면 맞는 파일을 이름 순으로 하나씩 돌린다.

```yaml
name: 장비 이벤트와 호스트 답
timeout: 60s
secs:
  - wait: connected              # 클라이언트가 붙을 때까지
    within: 30s
  - receive: S1F13               # 클라이언트가 통신 시작을 보냈는지
    within: 5s
  - send: S6F11_LotStarted       # 이벤트를 보내고
    reply: S6F12_EventReportAck  # 답이 이 정의와 맞는지
    values: true                 # 정의에 적힌 값(ACKC6 = 0)과도 맞는지
  - receive: S2F41_Start         # 클라이언트가 원격 명령을 보낼 때까지
    within: 10s
```

```powershell
.\NexaSimulator.Console.exe samples\secs\simulator.yaml --expect samples\secs\simulator.expect.yaml --report out\secs.xml
```

| 항목 | 내용 |
| --- | --- |
| `wait: connected` | 상대가 붙을 때까지(HSMS Selected) 기다린다. `within` 기본 30s. |
| `send` | 보낼 메시지: 그 연결의 SMD에 있는 이름. 요청(W)이면 연결의 T3까지 답을 기다리고, 답이 없으면 실패한다. |
| `reply` | `send`의 답이 이것이어야 한다. SxFy(`S6F12`)면 Stream·Function만, SMD의 이름이면 그 정의와 형식(형식, 길이, 리스트의 항목 수)까지 본다. 적지 않으면 답이 오기만 하면 된다. |
| `receive` | 상대가 이 메시지를 보낼 때까지 기다린다. SxFy 또는 SMD의 이름(그 정의와 형식이 맞는 것만). `within` 기본 3s. |
| `values` | `true`면 `reply`·`receive`를 SMD의 이름으로 견줄 때 정의에 적힌 값과도 맞아야 한다(빈 값, 자리표시, 되풀이되는 리스트 안은 빼고). |
| `link` | 연결 이름. 띄운 연결이 하나면 생략한다. |
| `delay` | 이 단계를 하기 전에 기다린다. 다른 것 없이 적으면 쉬기만 한다. |

- 한 단계에 `wait`, `send`, `receive` 가운데 하나를 적는다. 한 단계가 실패하면 남은 단계는 하지 않는다. 결과에는 "SECS 단계" 하나로 나온다(끝낸 단계 수/모든 단계 수).
- `receive`는 앞의 `receive`가 맞춘 메시지 뒤에 받은 것 가운데서 찾는다. 그 단계가 시작하기 전에 이미 받은 메시지도 맞으므로, 클라이언트가 붙자마자 보내는 메시지(S1F13)도 놓치지 않는다.
- 받았지만 형식이 달라 맞지 않았으면 실패 글에 다른 점을 적는다.
- 없는 연결 이름과 SMD에 없는 메시지 이름은 시작하기 전에 알린다.
- 화면에서는 기대 시험을 돌릴 수 없다. 콘솔 실행 파일로 돌린다.

### SECS 예제

`samples\secs`에 있다. 모두 지어낸 예제다.

| 파일 | 내용 |
| --- | --- |
| `example.smd` | 메시지 16개: S1F1·F2, S1F13·F14, S2F17·F18, S2F41(시작·멈춤)·F42, S5F1·F2, S6F11(작업 시작·끝)·F12, S10F3·F4. |
| `example-vendor.log` | 첫 줄이 `[시각] EQ>>HOST Stream=6 Function=11 Wbit=1 TxID=…` 꼴인 로그. 자동 형식으로는 읽지 못한다. |
| `log-formats\example-vendor.json` | 위 로그를 읽는 형식 파일. |
| `simulator.yaml` | 창 없이 띄우는 설정: 장비, Passive, 포트 5000, `example.smd`. |
| `scenarios\lot.scenario.yaml` | 시작 명령(S2F41)을 받으면 답하고 LOT 시작과 끝 이벤트를 보내는 시나리오. `simulator.yaml`이 쓴다. |
| `scenarios\alive.scenario.yaml` | 1분마다 S1F1을 보내 상대가 답하는지 보는 시나리오. |
| `simulator.expect.yaml` | 위 설정으로 돌리는 기대 파일: 붙기를 기다리고, S6F11을 보내 답(S6F12)을 보고, 알람(S5F1)을 보낸다. |
| `simulator-host.yaml` | 위 설정의 상대 노릇: 호스트, Active, 같은 포트. 받은 요청에 `example.smd`의 응답으로 답한다. |

클라이언트가 호스트일 때 해 보기:

1. `example.smd`를 연다. 역할은 장비, 방식은 클라이언트와 반대로(클라이언트가 Active면 Passive), 포트와 Device ID는 클라이언트와 같게 적는다.
2. "연결 시작"을 누르고 클라이언트를 띄운다. 붙으면 상태가 "연결됨"이 된다.
3. 클라이언트가 보낸 요청(S1F13, S2F41 등)이 아래 목록에 "받음"으로, SMD에 적힌 응답이 "보냄"으로 쌓인다.
4. `S6F11_LotStarted`를 골라 "보내기"를 누른다. 클라이언트의 답(S6F12)이 "받음"으로 쌓인다.
5. 시나리오 탭에서 "시나리오 열기"로 `scenarios\lot.scenario.yaml`을 연다. 클라이언트가 `S2F41`(START)을 보내면 HCACK 4로 답하고 LOT 시작 이벤트 하나와 끝 이벤트 셋을 보낸다.
6. 로그 뷰어 탭에 `example-vendor.log`를 끌어다 놓고 "SMD 만들기…"를 누른다. 변환 창에서 "모두 선택"을 켜고 "새 SMD로 열기"를 누르면 시뮬레이터 탭에 메시지 4개짜리 새 SMD가 열린다.

클라이언트 없이 해 보기: `tools\Start-SecsPair.cmd`를 더블클릭한다. 장비 창(Passive)과 호스트 창(Active)이 `example.smd`를 열고 떠서 서로 붙는다. 호스트 쪽에서 `S2F41_Start`를 보내면 장비 쪽이 `S2F42_HostCommandAck`로 답한다. 손으로 하려면 `NexaSimulator.exe samples\secs\example.smd`를 두 번 띄워 한쪽은 장비·Passive, 다른 쪽은 호스트·Active로 하고 포트를 같게 맞춰 양쪽에서 "연결 시작"을 누른다.

창 없이 해 보기: 창 둘에서 아래를 하나씩 띄운다. 호스트 쪽이 붙으면 장비 쪽이 S6F11과 S5F1을 보내고, 호스트 쪽이 SMD의 응답으로 답해 기대 시험이 통과한다(종료 코드 0). 호스트 쪽은 Ctrl+C로 끝낸다.

```powershell
.\NexaSimulator.Console.exe samples\secs\simulator.yaml --expect samples\secs\simulator.expect.yaml   # 장비: 기대 시험
.\NexaSimulator.Console.exe samples\secs\simulator-host.yaml                                          # 호스트: 상대 노릇
```

## 확인한 것과 남은 것

**확인했다:**

- 클라이언트 PLC 드라이버가 에뮬레이터에 접속했고, 예제 MAP 5블록을 모두 읽었다.
- 드라이버의 LOT 시작 요청 쓰기가 예제 워크플로우 응답(RESULT=1, REPLY=1, 5초 뒤 해제)으로 이어졌다.
- 값 모양은 위 표와 같다(테스트 `TagTests`, `DeviceTests`).
- 시나리오 예제의 주고받기와 수동 흐름을 MC 프레임으로 끝까지 돌렸다(테스트 `ScenarioTests`).
- 시험용 클라이언트(`tools\MCProtocolTestSet`)를 예제 장치에 붙여 D 워드 쓰기·읽기와 샘플 응답을 화면으로 확인했다.
- 통신 이상(지연, 오류 응답, 응답 안 함, 끊기)을 MC 프레임으로 확인했다(테스트 `CommFaultTests`, 바이너리·ASCII).
- 기대 파일의 `client` 단계와 원격 제어 `?as=client`가 MC 일괄 쓰기로 `source: client` 트리거를 거는 것을 확인했다(테스트 `ClientWriterTests`, `ExpectationTests`, `RemoteControlTests`). 기대 시험 샘플이 이것으로 LOT 시작을 끝까지 주고받는다.
- MCP 서버(`--mcp`)를 NexaCoder의 MCP 클라이언트(`nexacoder mcp`)에 붙여 도구 12개를 읽었다. 도구 호출(띄우기, 클라이언트처럼 쓰기, 읽기, 기대 시험, 닫기)은 콘솔 exe에 JSON 줄을 보내 확인했다(테스트 `McpServerTests`). 실제 모델로 돌린 결과는 아래에 적었다.
- `--init-agent`로 시나리오 예제 복사본에 키트를 쓰고, 정해 둔 답을 보내는 가짜 모델 서버로 NexaCoder를 돌렸다. NexaCoder가 키트의 MCP 서버를 띄웠고, `AGENTS.md`와 레시피가 프롬프트에 들어갔다. 모델이 `plc_emu_tags`로 이름을 찾고 틀린 포트로 워크플로우를 쓰자 자동 검사가 실패 출력을 돌려주었고, 고친 뒤에는 검사가 통과했다(테스트 `AgentKitTests`는 키트의 모양을 본다).
- 실제 모델(Qwen3-VL 8B, 컨텍스트 8K)로 키트를 한 번 돌렸다(0.4.0 키트, 도구 12개). "포트 상태 요청" 신호 찾기는 통과했지만 영어 낱말로 네 번 찾아야 했고, 워크플로우 쓰기는 실패했다: 도구와 규칙이 첫 요청의 7,778/7,900 토큰을 차지해, 모델이 쓰는 법(`emu_nodes`)을 읽지 않고 형식을 지어냈다. 키트 도구를 다섯 개로 줄이고, 줄임말·MAP 주석으로 찾게 하고, 틀린 노드·트리거 모양을 알리는 말을 넣은 것은 이 결과 때문이다.
- 고친 키트(도구 다섯 개)로 같은 모델에 다시 돌렸다. 신호 찾기는 한 번에 통과했다(39초, 첫 요청 5,588/7,900 토큰). 워크플로우는 검사를 통과하는 모양까지 썼지만 트리거가 없고 노드를 잇지 않았는데 검사는 "문제 없음"이었다. 기대 파일은 워크플로우 폴더에 항목 이름만 적어 썼고, 자동 검사가 폴더 바로 안의 기대 파일만 돌려 통과로 끝났다. 트리거·연결 경고, 하위 폴더까지 도는 자동 검사, 항목 이름만 적은 조건 읽기는 이 결과 때문이다.
- 그 키트로 한 번 더 돌렸다(과제마다 깨끗한 폴더에서). 신호 찾기는 통과했고(40초), 워크플로우와 기대 파일은 실패했지만 이번에는 실패로 끝났다. 모델은 이번에도 `emu_nodes`를 `part: expect`로만 불러 워크플로우 형식을 지어냈고, 검사가 "포트를 적는다"고만 해 노드에 여섯 번 적었다. 기대 파일은 조건을 `when:` 아래에 `이름: 값`으로 나눠 적었는데 오류가 고칠 곳을 말하지 않았다. 고칠 글을 그대로 보이는 오류, 순서에 적은 `part: workflow`, 나눠 적은 조건 읽기는 이 결과 때문이다. 고친 뒤 실제 모델로는 아직 다시 재지 않았다.
- SECS 시뮬레이터의 창을 시험에서 만들어, 호스트 노릇을 하는 세션과 HSMS(TCP)로 붙였다. 받은 요청에 SMD의 응답으로 답하기, 골라 보내기, 손으로 답하기, "기록 안 함", 기록 파일을 확인했다(테스트 `SecsWindowTests`). 응답 지연, 끊기, 다시 보내기, SMD에 넣기도 같은 시험이 본다. 세션끼리 주고받기, 끊긴 뒤 다시 붙기, 자동 응답 세 가지, 쓰이고 있는 포트 알리기, 접속을 기다리다 바로 멈추기는 `SecsSessionTests`가 본다.
- 창 없는 SECS 연결: `NexaSimulator.Console.exe` 둘(장비·Passive는 `simulator.yaml`, 호스트·Active는 `simulator-host.yaml`)을 띄워 서로 붙이고, 장비 쪽 기대 시험(`simulator.expect.yaml`)이 S6F11과 S5F1을 보내 답을 받아 통과하는 것(종료 코드 0, JUnit XML), 연결마다 기록 파일이 생기는 것을 실제 실행 파일로 봤다. CI도 같은 것을 돌린다. 호스트 세션의 요청에 SMD의 응답으로 답하기, 형식이 다른 요청의 경고, `--check`는 시험으로 확인했다(테스트 `SecsLinkTests`).
- 시나리오: 콘솔 실행 파일 둘을 붙이고 호스트 쪽 원격 제어로 `S2F41_Start`를 보냈다. 장비 쪽 예제 시나리오가 HCACK 4로 답하고 이벤트 네 개를 보내 답을 받았다. `--run`은 종료 코드 0으로 끝났다. 시작 조건 네 가지, 끊김, 멈추기, 틀린 파일은 시험으로 확인했다(테스트 `ScenarioTests`).
- 시나리오 탭: 캡처 스크립트로 창 둘(장비, 호스트)을 만들어 HSMS로 붙이고, 호스트 창에서 `S2F41_Start`를 보내, 장비 창의 예제 시나리오가 끝까지 돌고 단계마다 결과가 나오는 것을 화면 그림으로 봤다. 만들기, 저장, 틀린 곳 알림, 저장 안 한 것 묻기, 주고받은 메시지로 만들기는 시험으로 확인했다(테스트 `SecsWindowTests`, `ScenarioEditTests`).
- 콘솔의 `--smd-from-log`로 예제 로그에서 SMD를 만들었다(정의 4개. 있는 파일은 덮어쓰지 않는다).
- 원격 제어의 `/api/secs`: 콘솔 실행 파일 둘을 붙여 놓고 `curl`로 `/api/status`를 읽고, S6F11을 이름으로 보내 답(S6F12)을 받고, 오간 메시지를 읽었다. 본문 글로 보내기와 오류 응답(404, 409, 504)은 시험으로 확인했다(테스트 `SecsLinkTests`).
- 제품을 나눈 뒤: `NexaEmulator.Console.exe`는 `--secs`를 모르는 옵션으로 알리고, PLC 샘플 기대 시험은 그대로 통과한다. `tools\Start-SecsPair.ps1`로 `NexaSimulator.exe` 창 둘을 띄워 프로필 이름이 창 제목에 보이고 서로 붙는 것("연결됨")을 실제 프로그램으로 봤다.
- SMD를 열어 그대로 저장하면 정의가 모두 같고, 모르는 헤더 항목이 남는다. 표준 메시지 36개가 모두 파일로 갔다가 돌아온다(테스트 `SecsSmdTests`).
- 형식 검사: 적힌 개수와 항목 수가 다른 SMD, 개수 표기가 내용과 다른 본문 글과 로그, 리스트의 항목 수가 정의와 다른 메시지를 받았을 때의 알림을 시험으로 확인했다(테스트 `SecsSmdTests`, `SecsLogTests`, `SecsWindowTests`). 실제 사양서로 만든 SMD로는 보지 않았다.
- 로그 뷰어가 이 프로그램의 기록 파일, NexaGEM 트레이스 파일과 로거 출력, 여러 줄 본문, 형식 파일로 더한 예제 로그를 읽는다. 로그로 만든 SMD로 그 로그를 비교하면 모두 맞는다(테스트 `SecsLogTests`, `SecsWindowTests`).

**남았다:**

- 실제 클라이언트의 MAP 파일과 IOConfig.json으로 확인하지 않았다(레포에는 가짜 예제만 둔다). 워드 비트 Points 형식(`0:1`이냐 `1:1`이냐)을 거기서 봐야 한다.
- 클라이언트 프로그램 전체를 붙여 보지는 않았다. 드라이버만 붙였다. 시나리오 예제도 클라이언트 프로그램으로는 돌려 보지 않았다.
- 시나리오에서 코드로 정하지 못한 것: 글자 블록의 워드 수, 알람 항목 이름 형식, REQUEST_PORT_STATE(클라이언트 3)에 대한 설비의 답.
- 다중 블록 명령(0406/1406)은 에뮬레이터가 받지만, 시험에서 드라이버는 단일 블록 명령(0401/1401)만 보냈다. 태그로 고른 통신 이상이 다중 블록·랜덤 명령에 걸리는 것은 시험 프레임으로 확인했다(`CommFaultTests`).
- SECS 시뮬레이터를 실제 클라이언트나 업체 드라이버와 붙여 보지 않았다. 시험에서 상대는 이 프로그램의 세션이다.
- 실제 업체 로그와 현장의 SMD 파일로 확인하지 않았다(레포에는 지어낸 예제만 둔다). 실제 로그를 받아 형식 파일을 맞춰야 한다.
- SECS 시뮬레이터의 화면은 시험과 화면 그림(밝게·어둡게)으로 확인했다. 창이 뜨고 서로 붙는 것까지는 실제 프로그램으로 봤고, 손으로 눌러 보지는 않았다. 밝게·어둡게는 탭 이름 줄 오른쪽 끝의 단추로 바꾼다(처음 띄울 때는 0.4.x에서 고른 테마를 읽어 온다).

## 레포 구조

| 경로 | 내용 |
| --- | --- |
| `src/NexaEmulator.Core` | PLC 에뮬레이터의 로직: 설정, MAP·IOConfig 읽기, 장치(MC 서버), 워크플로우 노드·트리거·실행, 기대 시험·통신 기록 재생·부하 시험(`Testing`), 원격 제어, MC 클라이언트, 에이전트용 MCP 서버(`Mcp`) |
| `src/NexaEmulator.Console` | PLC 에뮬레이터의 창 없는 콘솔 모드(`NexaEmulator.Console.exe`). 인자와 Ctrl+C만 받고, 일은 Core의 `HeadlessRunner`가 한다 |
| `src/NexaEmulator.Desktop` | PLC 에뮬레이터의 WPF 화면(`NexaEmulator.exe`) |
| `src/NexaSimulator.Core` | SECS 시뮬레이터의 로직: SMD, 본문 글, 로그 읽기, 로그로 SMD 만들기, SMD와 비교, HSMS 세션(`Secs`), 설정(`simulator.yaml`), 시나리오(`Scenarios`), 창 없이 띄우기·원격 제어(`Runtime`), 기대 시험(`Testing`) |
| `src/NexaSimulator.Console` | SECS 시뮬레이터의 창 없는 콘솔 모드(`NexaSimulator.Console.exe`) |
| `src/NexaSimulator.Desktop` | SECS 시뮬레이터의 WPF 화면(`NexaSimulator.exe`). 창은 `SecsWindow`, 명령줄은 `StartupOptions`다 |
| `src/NexaOps.Common` | 두 제품이 같이 쓰는 로직: 파일을 안전하게 쓰기, 빌드 버전 읽기, 기대 시험 결과 파일(JUnit·TRX), 원격 제어의 HTTP 서버, YAML 오류 위치 |
| `src/NexaOps.Common.Wpf` | 두 제품이 같이 쓰는 화면 부품: 색과 글자 크기(`Themes`), 밝게·어둡게, 알림 막대, 표의 열 기억, 창 배치 기억 |
| `tests/NexaEmulator.Tests` | PLC 에뮬레이터의 xUnit 테스트. 샘플 핸드셰이크를 MC 프레임으로 끝까지 돌리는 테스트 포함. 프로젝트 파일 규칙(`ProjectFileTests`)은 솔루션의 모든 프로젝트를 본다 |
| `tests/NexaSimulator.Tests` | SECS 시뮬레이터의 xUnit 테스트(`Secs*Tests`, `ScenarioTests`, `ProgramTests`) |
| `samples` | 가짜 예제: emulator.yaml, emulator-ioconfig.yaml(IOConfig도 쓰는 것), 기대 시험(emulator.expect.yaml), MAP, IOConfig, 워크플로우(참고 워크플로우 포함). `samples/ports`는 포트가 둘인 장치, `samples/scenario`는 로더·메인·언로더 시나리오 예제(기대 시험 포함), `samples/secs`는 SECS 예제(SMD, 로그, 로그 형식 파일, simulator.yaml) |
| `lib` | NexaLogic·NexaFramework·NexaGEM DLL과 출처 |
| `docs` | `secs-simulator-design.md`: SECS 시뮬레이터의 설계와 남은 일 |
| `.github/workflows` | `build.yml`: push·PR마다 빌드와 시험, 두 제품의 기대 시험 샘플, 서비스 설치 시험. `release.yml`: 태그 `v*`를 올리면 릴리스 |
| `tools/MCProtocolTestSet` | 시험용 MC 3E·4E 클라이언트 실행 파일(MIT, 소스 없음). D·W 워드를 읽고 써 본다 |
| `tools/QoderSecs` | 시험용 SECS 호스트·장비 실행 파일(MIT, 소스 없음). NexaSimulator와 메시지를 주고받아 본다 |
| `tools/Start-SecsPair.cmd`, `.ps1` | SECS 시뮬레이터 창 둘(장비, 호스트)을 띄워 서로 붙인다. 화면을 손으로 시험할 때 쓴다 |
| `tools/Make-AppIcon.ps1` | 앱 아이콘을 다시 만든다. 원본은 각 Desktop 프로젝트 `Assets`의 SVG이고, Edge로 그려 `.ico`(16·20·24·32·40·48·64·256px)를 쓴다. `-Name NexaSimulator`면 SECS 시뮬레이터의 것 |
| `tools/Test-Service.ps1` | Windows 서비스 설치 시험(관리자). `dist`의 PLC 에뮬레이터를 시험용 서비스로 설치해 보고 지운다 |

실제 클라이언트 설정 파일, 실제 SMD와 통신 로그, 클라이언트 PLC 드라이버·로그 DLL은 이 레포에 넣지 않는다.
