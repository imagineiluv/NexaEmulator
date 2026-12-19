# MCProtocolTestSet 클라이언트 — 시험용 MC 클라이언트

NexaEmulator에 붙여 D·W 워드를 읽고 써 보는 MC 프로토콜 클라이언트(WinForms 화면)다. 빌드한 실행 파일만 넣었고 소스는 넣지 않았다.

| 항목 | 내용 |
| --- | --- |
| 원본 | <https://github.com/froggy96/MCProtocolTestSet> (MIT. `LICENSE.txt`는 원본 그대로다) |
| 커밋 | `fafa123868e705f879d821381012a4029643dc98` |
| 넣은 것 | `MCProtocolClient` 프로젝트의 Release 출력. 원본의 에뮬레이터(`MCProtocolPLCEmulator`)와 `CommonInterface`, `PMcProtocol.dll`은 클라이언트가 쓰지 않아 넣지 않았다. |
| 빌드 | MSBuild 17.8(Visual Studio 2022), `msbuild MCProtocolClient\MCProtocolClient.csproj -p:Configuration=Release -p:DebugType=None -p:DebugSymbols=false -p:Deterministic=true`(PDB 경로가 실행 파일에 들어가지 않게) |
| 실행 조건 | .NET Framework 4.8(Windows 10/11에 들어 있다). .NET 기본 어셈블리만 참조한다. |

| 파일 | SHA-256 |
| --- | --- |
| `MCProtocolClient.exe` | `19e75b5573d531a6f87c0f47043d73080429eef8193fb1dd7cf4cf09270fbb31` |
| `MCProtocolClient.exe.config` | `f82338e8e9c746b5d95cd2ccc7bf94dd5de2b9b8982fffddf2118e475de50e15` |

`ProjectFileTests.Tool_files_match_the_hashes_in_their_readme`가 이 표의 해시와 파일을 비교한다. 다시 빌드해 바꾸면 이 표도 같이 고친다.

## 할 수 있는 것

- TCP, 바이너리 MC 3E·4E(연결할 때 고른다. 기본 MC3E).
- 워드 일괄 읽기(0401)와 쓰기(1401). D는 10진 주소(`D2000`), W는 16진 주소(`W1000`)로 적는다.
- 쓰기 값: 16진, 10진, 글자, float(2워드), double(4워드). 비트 장치(B, M 등)와 다른 명령은 없다.

## NexaEmulator에 붙이기

1. NexaEmulator를 `samples\emulator.yaml`로 띄운다(장치 EQ01_PLC, 127.0.0.1:5000).
2. `MCProtocolClient.exe`를 실행하고 Server Setting에 `127.0.0.1`과 `5000`을 넣고 MC3E에서 **Open**을 누른다. Client Connection이 `Connected: True`가 된다.
3. Target Address `D2011`, Value Decimal `25`로 **Write**, 이어서 `D2000`에 `1`을 **Write**한다(LOT 시작 요청의 QTY와 REQ).
4. Start Address `D2100`, Count `2`로 **Read**하면 샘플 워크플로우가 쓴 응답 `1`, `1`(REPLY, RESULT)이 보인다.
5. `D2000`에 `0`을 쓰면 응답도 `0`, `0`이 된다.

2026-12-19에 위 순서와 16진 쓰기(`D5000` = `1234`)를 확인했다. 에뮬레이터 화면에는 "클라이언트 연결 1"이 보였다.
