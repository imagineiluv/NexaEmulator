# QoderSecs — 시험용 SECS 호스트·장비

NexaSimulator에 붙여 SECS 메시지를 주고받아 보는 HSMS 프로그램(WPF 화면)이다. 만든 곳이 NexaSimulator와 달라, NexaSimulator끼리 붙일 때 보이지 않는 차이를 찾을 수 있다. 릴리스의 실행 파일만 넣었고 소스는 넣지 않았다.

| 항목 | 내용 |
| --- | --- |
| 원본 | <https://github.com/Moomarc/QoderSecs> 릴리스 `v2.0.0`의 `QoderSecs-ko.exe`(MIT. `LICENSE.txt`는 원본 그대로다) |
| 커밋 | 실행 파일에 적힌 것은 `c56c9b34fd6bb3a778aeafa6f663465f876ceaf0`. 이 커밋은 원본 레포에서 찾을 수 없다(태그 `v2.0.0`은 `c134b699`). 릴리스 글에는 2026-12-21에 고친 파일로 바꿨다고 적혀 있다. |
| 확인 | 릴리스가 알리는 SHA-256과 파일이 같고, Windows Defender 검사에서 나온 것이 없다. 코드 서명은 없어서 처음 실행할 때 Windows가 경고할 수 있다. |
| 실행 조건 | .NET 8 이상의 Windows Desktop Runtime(x64). Windows에 들어 있지 않아 따로 설치한다. |

| 파일 | SHA-256 |
| --- | --- |
| `QoderSecs-ko.exe` | `5ae89ad7a8aa3c91ca9f56c0f98105895d8e29a297417982ab4f812337f4aca3` |

`ProjectFileTests.Tool_files_match_the_hashes_in_their_readme`가 이 표의 해시와 파일을 비교한다. 새 버전으로 바꾸면 이 표도 같이 고친다. 함께 묶인 라이브러리의 라이선스는 `THIRD-PARTY-NOTICES.txt`에 있다.

실행하면 옆에 `QoderSecsData` 폴더(연결 설정, 메시지 묶음 예제, 로그)를 만든다. git에는 올라가지 않는다.

## NexaSimulator에 붙이기

1. NexaSimulator를 예제로 띄운다: `NexaSimulator.Console.exe samples\secs\simulator.yaml`(장비, Passive, 127.0.0.1:5000, Device ID 0). 화면에서는 `samples\secs\example.smd`를 열고 같은 값으로 "연결 시작"을 누른다.
2. `QoderSecs-ko.exe`를 실행한다. 처음 값이 Host, Active, 127.0.0.1:5000, Dev 0이라 그대로 **연결**을 누른다. "연결됨"으로 바뀐다.
3. **파일 → .sxml 가져오기**에서 `QoderSecsData\message-set\sample-msg-rich.sxml`을 연다.
4. 목록에서 `S1F1 AreYouThere`를 고르고 **보내기**를 누르면 S1F2가 온다. `S1F13`에는 S1F14가, `S2F41 START`에는 S2F42가 온다.
5. NexaSimulator에서 `S6F11_LotStarted`를 보내면 QoderSecs가 S6F12로 답한다.

묶음을 가져오기 전에는 받은 요청에 답하지 않는다. 그동안 예제의 "연결 확인" 시나리오가 보낸 S1F1은 T3 시간 초과가 된다. 묶음의 `S2F41 START`는 파라미터가 없어서 NexaSimulator가 "정의와 다르다"고 알린다. 예제 SMD의 정의에는 파라미터가 2개다.

2026-12-25에 위 순서를 콘솔 실행 파일(1번)과 포트 5988, Device ID 1로 바꿔 확인했다. QoderSecs를 장비나 Passive로 쓰는 것과 SECS-I(시리얼)는 확인하지 않았다.
