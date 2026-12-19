# lib — 소스 대신 넣은 DLL

폐쇄망 PC는 GitHub에서 이 레포만 받아 Visual Studio 2019로 빌드한다. 하위 모듈은 쓸 수 없다(GitHub ZIP에는 하위 모듈 내용이 없다). 그래서 아래 두 라이브러리는 빌드한 DLL을 넣었다. 나머지 패키지(System.Text.Json 등)는 NuGet 미러에서 받는다.

| 파일 | 원본 | 버전·커밋 | SHA-256 |
| --- | --- | --- | --- |
| `NexaLogic/NexaLogic.Plc.Simulator.dll` | NexaLogic `src/NexaLogic.Plc.Simulator` (netstandard2.0) | 0.2.0, `main` 커밋 `7872e5e10014800f6585a962ea9d570f42dbb938`(PR #80 병합) | `b8fd6769a58c71571c0e7da5f96cbfe3697abb3d7ca06fc9bc868e9a83e600a7` |
| `NexaFramework/NexaFramework.Workflow.dll` | NexaFramework `NexaFramework.Workflow` (net48) | 2.0.0-preview.1, 커밋 `48ad2df9bdaf1ff26f48d68352a0e13b617e2802` | `806b2ed869aba0fe1ee67f6c8cdda9d55ce98f2f34cba915d768899b834ea9d0` |

`ProjectFileTests.Lib_dlls_match_the_hashes_in_their_readme`가 이 표의 해시와 파일을 비교한다. DLL을 바꾸면 이 표도 같이 고친다.

두 DLL 모두 디버그 정보 없이 빌드한다(`-p:DebugType=None -p:DebugSymbols=false -p:IncludeSymbols=false`). 그래야 빌드한 PC의 폴더 경로(PDB 경로)가 DLL에 남지 않는다. 디버그 정보만 빠지고 코드(IL)는 같다.

## NexaLogic.Plc.Simulator

- MC 3E 서버. 에뮬레이터가 쓰는 기능은 NexaLogic 이슈 #77(PR #78, main에 병합됨)에서 넣었다:
  - 0406/1406 다중 블록
  - 장치별 메모리(X Y M L F B SB D W R ZR SW)
  - 오류 응답(C059 등)
  - 쓰기·접속 알림
  - 바인드 주소
  - 비트 단위 니블 순서(앞 점이 위쪽 4비트)
- NexaLogic 이슈 #79(PR #80, main에 병합됨)에서 더 넣은 것:
  - 마스크 쓰기(`WriteWordsMasked`): 워드 안의 일부 비트만 한 잠금 안에서 바꾼다. 클라이언트가 같은 워드에 쓴 값을 덮지 않는다.
  - 요청 단위 읽기 알림(`Read`): 클라이언트 읽기 요청마다 블록과 돌려준 값을 알린다.
- 다시 만들기(.NET SDK 8.0.4xx, NexaLogic 작업 폴더에서):

  ```
  dotnet pack src/NexaLogic.Plc.Simulator/NexaLogic.Plc.Simulator.csproj -c Release -p:NexaLogicPackTestFixtures=true -p:DebugType=None -p:DebugSymbols=false -p:IncludeSymbols=false -o <폴더>
  ```

  만든 `.nupkg`(zip)에서 `lib/netstandard2.0/NexaLogic.Plc.Simulator.dll`만 꺼낸다.
- 이 DLL은 OPC UA 패키지(OPCFoundation.NetStandard.Opc.Ua.*)도 참조하지만, 에뮬레이터는 MC 서버만 쓰므로 그 패키지는 넣지 않는다. .NET은 쓰지 않는 형식이 든 어셈블리를 읽지 않는다.

## NexaFramework.Workflow

- 워크플로우 정의(canonical v2) 읽기·쓰기, 컴파일, 실행.
- 다시 만들기(.NET SDK 10.0.4xx, NexaFramework 작업 폴더에서): `NexaFramework.Workflow` 프로젝트를 `dotnet pack -c Release -p:DebugType=None -p:DebugSymbols=false -p:IncludeSymbols=false`로 묶고, `.nupkg`에서 `lib/net48/NexaFramework.Workflow.dll`만 꺼낸다.
- net48에서 필요한 패키지는 `src/NexaEmulator.Core/NexaEmulator.Core.csproj`에 같은 버전으로 적었다:
  - Microsoft.Bcl.AsyncInterfaces
  - System.Collections.Immutable
  - System.Diagnostics.DiagnosticSource
  - System.Runtime.CompilerServices.Unsafe
  - System.Text.Json
  - System.Threading.Channels
  - System.Threading.Tasks.Dataflow
  - System.Threading.Tasks.Extensions

## 공개 범위

두 원본 레포는 비공개다. 이 레포를 공개하면 DLL(디컴파일하면 코드가 보인다)도 공개된다. 그래도 된다는 레포 주인의 결정으로 넣었다. 소스 파일, PDB, XML 문서는 넣지 않았다.
