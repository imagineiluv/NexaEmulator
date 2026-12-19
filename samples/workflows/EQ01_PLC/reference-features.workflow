{
  "version": "2.0",
  "metadata": {
    "id": "reference",
    "name": "참고: 워크플로우 기능 모음",
    "description": "워크플로우에 쓸 수 있는 기능을 한 번씩 써 본 참고용이다. 화면에서 \"실행\"으로 돌리고 진행 탭에서 노드 순서를 본다.\n- 노드: 값 쓰기(항목 하나, 블록 전체), 값 확인(숫자 ge, 글자 eq, ne), 값 기다리기(matched/timeout), 값 복사, 기다리기, 기록.\n- 자리표시: 값과 기록 내용에 {태그.항목}을 넣으면 그 항목의 지금 값으로, {태그.항목+1}은 1을 더한 값으로 바뀐다(lot_same, done 기록). 응답에 요청 값을 돌려줄 때 쓴다.\n- 값 모양: 비트 장치(B), 워드 비트(W1000.1), 정수 2워드, EXP, Multiplier 0.1, 글자(A).\n- 흐름: 한 노드에서 두 갈래로 나가면 동시에 돈다. 두 갈래를 모두 기다릴 때는 joinPolicy all, 참/거짓처럼 한쪽만 오는 갈래를 합칠 때는 any.\n- 트리거: 이 파일은 수동(실행 중에 또 누르면 끝난 뒤 이어서). 다른 트리거는 startup(장치 시작), interval(간격), write(클라이언트가 블록에 쓸 때) — samples의 다른 워크플로우를 본다.\n- 되돌아가는 연결(반복)은 만들 수 없다. 반복은 펼쳐 적거나, 다른 워크플로우의 write 트리거(source any)로 잇는다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "on": "manual",
          "whileRunning": "queue"
        }
      }
    }
  },
  "graph": {
    "nodes": [
      {
        "id": "start",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "참고 워크플로우를 시작한다. 노드 이름에 기능을 적었다."
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "busy_on",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "item": "BUSY",
          "tag": "EQ01_SIGNAL",
          "value": "1"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "temp",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "item": "TEMPERATURE",
          "tag": "EQ01_PROCESS_DATA",
          "value": "1.25E3"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "pressure",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "item": "PRESSURE",
          "tag": "EQ01_PROCESS_DATA",
          "value": "1.5"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "count",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "item": "COUNT",
          "tag": "EQ01_PROCESS_DATA",
          "value": "70000"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "pause",
        "typeId": "delay",
        "joinPolicy": "all",
        "properties": {
          "ms": 300
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "run_on",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "item": "RUN",
          "tag": "EQ01_STATUS",
          "value": "1"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "lot_id",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "item": "LOT_ID",
          "tag": "EQ01_LOT_START_REQ",
          "value": "LOT-0001"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "joined",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "갈래 A와 B가 모두 끝났다(joinPolicy all)."
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "check_count",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "item": "COUNT",
          "op": "ge",
          "tag": "EQ01_PROCESS_DATA",
          "value": "70000"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "true",
            "direction": "output"
          },
          {
            "id": "false",
            "direction": "output"
          }
        ]
      },
      {
        "id": "mode",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "item": "MODE",
          "tag": "EQ01_STATUS",
          "value": "2"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "small",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "COUNT가 70000보다 작다."
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "check_lot",
        "typeId": "plc.check",
        "joinPolicy": "any",
        "properties": {
          "item": "LOT_ID",
          "op": "eq",
          "tag": "EQ01_LOT_START_REQ",
          "value": "LOT-0001"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "true",
            "direction": "output"
          },
          {
            "id": "false",
            "direction": "output"
          }
        ]
      },
      {
        "id": "lot_same",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "로트 ID가 맞다: {EQ01_LOT_START_REQ.LOT_ID}. 값에 {{태그.항목}}을 넣으면 지금 값으로 바뀐다."
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "lot_diff",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "로트 ID가 다르다."
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "reply_on",
        "typeId": "plc.write",
        "joinPolicy": "any",
        "properties": {
          "tag": "EQ01_LOT_START_REPLY",
          "value": "1,1"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "wait_req",
        "typeId": "plc.wait",
        "joinPolicy": "all",
        "properties": {
          "item": "REQ",
          "op": "eq",
          "tag": "EQ01_LOT_START_REQ",
          "timeoutMs": 3000,
          "value": "1"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "matched",
            "direction": "output"
          },
          {
            "id": "timeout",
            "direction": "output"
          }
        ]
      },
      {
        "id": "got_req",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "REQ=1이 왔다. 태그 탭에서 REQ를 1로 바꾸면 이쪽으로 온다."
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "no_req",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "3초 안에 REQ=1이 오지 않았다."
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "echo",
        "typeId": "plc.copy",
        "joinPolicy": "any",
        "properties": {
          "fromItem": "REQ",
          "fromTag": "EQ01_LOT_START_REQ",
          "item": "REPLY",
          "tag": "EQ01_LOT_START_REPLY"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "reply_off",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EQ01_LOT_START_REPLY",
          "value": "0,0"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "check_alarm",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "item": "ALARM_CODE",
          "op": "ne",
          "tag": "EQ01_STATUS",
          "value": "0"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "true",
            "direction": "output"
          },
          {
            "id": "false",
            "direction": "output"
          }
        ]
      },
      {
        "id": "alarm",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "ALARM_CODE가 0이 아니다. COMPLETE를 올리지 않는다."
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "complete_on",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "item": "COMPLETE",
          "tag": "EQ01_SIGNAL",
          "value": "1"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "busy_off",
        "typeId": "plc.write",
        "joinPolicy": "any",
        "properties": {
          "item": "BUSY",
          "tag": "EQ01_SIGNAL",
          "value": "0"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "hold",
        "typeId": "delay",
        "joinPolicy": "all",
        "properties": {
          "ms": 500
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "complete_off",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "item": "COMPLETE",
          "tag": "EQ01_SIGNAL",
          "value": "0"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      },
      {
        "id": "done",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "참고 워크플로우가 끝났다. COUNT {EQ01_PROCESS_DATA.COUNT}, 하나 더하면 {EQ01_PROCESS_DATA.COUNT+1}, 중괄호 글자는 {{ }}."
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          }
        ]
      }
    ],
    "edges": [
      {
        "id": "e1",
        "from": {
          "nodeId": "start",
          "portId": "out"
        },
        "to": {
          "nodeId": "busy_on",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "busy_on",
          "portId": "out"
        },
        "to": {
          "nodeId": "temp",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "busy_on",
          "portId": "out"
        },
        "to": {
          "nodeId": "pause",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "temp",
          "portId": "out"
        },
        "to": {
          "nodeId": "pressure",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "pressure",
          "portId": "out"
        },
        "to": {
          "nodeId": "count",
          "portId": "in"
        }
      },
      {
        "id": "e6",
        "from": {
          "nodeId": "pause",
          "portId": "out"
        },
        "to": {
          "nodeId": "run_on",
          "portId": "in"
        }
      },
      {
        "id": "e7",
        "from": {
          "nodeId": "run_on",
          "portId": "out"
        },
        "to": {
          "nodeId": "lot_id",
          "portId": "in"
        }
      },
      {
        "id": "e8",
        "from": {
          "nodeId": "count",
          "portId": "out"
        },
        "to": {
          "nodeId": "joined",
          "portId": "in"
        }
      },
      {
        "id": "e9",
        "from": {
          "nodeId": "lot_id",
          "portId": "out"
        },
        "to": {
          "nodeId": "joined",
          "portId": "in"
        }
      },
      {
        "id": "e10",
        "from": {
          "nodeId": "joined",
          "portId": "out"
        },
        "to": {
          "nodeId": "check_count",
          "portId": "in"
        }
      },
      {
        "id": "e11",
        "from": {
          "nodeId": "check_count",
          "portId": "true"
        },
        "to": {
          "nodeId": "mode",
          "portId": "in"
        }
      },
      {
        "id": "e12",
        "from": {
          "nodeId": "check_count",
          "portId": "false"
        },
        "to": {
          "nodeId": "small",
          "portId": "in"
        }
      },
      {
        "id": "e13",
        "from": {
          "nodeId": "mode",
          "portId": "out"
        },
        "to": {
          "nodeId": "check_lot",
          "portId": "in"
        }
      },
      {
        "id": "e14",
        "from": {
          "nodeId": "small",
          "portId": "out"
        },
        "to": {
          "nodeId": "check_lot",
          "portId": "in"
        }
      },
      {
        "id": "e15",
        "from": {
          "nodeId": "check_lot",
          "portId": "true"
        },
        "to": {
          "nodeId": "lot_same",
          "portId": "in"
        }
      },
      {
        "id": "e16",
        "from": {
          "nodeId": "check_lot",
          "portId": "false"
        },
        "to": {
          "nodeId": "lot_diff",
          "portId": "in"
        }
      },
      {
        "id": "e17",
        "from": {
          "nodeId": "lot_same",
          "portId": "out"
        },
        "to": {
          "nodeId": "reply_on",
          "portId": "in"
        }
      },
      {
        "id": "e18",
        "from": {
          "nodeId": "lot_diff",
          "portId": "out"
        },
        "to": {
          "nodeId": "reply_on",
          "portId": "in"
        }
      },
      {
        "id": "e19",
        "from": {
          "nodeId": "reply_on",
          "portId": "out"
        },
        "to": {
          "nodeId": "wait_req",
          "portId": "in"
        }
      },
      {
        "id": "e20",
        "from": {
          "nodeId": "wait_req",
          "portId": "matched"
        },
        "to": {
          "nodeId": "got_req",
          "portId": "in"
        }
      },
      {
        "id": "e21",
        "from": {
          "nodeId": "wait_req",
          "portId": "timeout"
        },
        "to": {
          "nodeId": "no_req",
          "portId": "in"
        }
      },
      {
        "id": "e22",
        "from": {
          "nodeId": "got_req",
          "portId": "out"
        },
        "to": {
          "nodeId": "echo",
          "portId": "in"
        }
      },
      {
        "id": "e23",
        "from": {
          "nodeId": "no_req",
          "portId": "out"
        },
        "to": {
          "nodeId": "echo",
          "portId": "in"
        }
      },
      {
        "id": "e24",
        "from": {
          "nodeId": "echo",
          "portId": "out"
        },
        "to": {
          "nodeId": "reply_off",
          "portId": "in"
        }
      },
      {
        "id": "e25",
        "from": {
          "nodeId": "reply_off",
          "portId": "out"
        },
        "to": {
          "nodeId": "check_alarm",
          "portId": "in"
        }
      },
      {
        "id": "e26",
        "from": {
          "nodeId": "check_alarm",
          "portId": "true"
        },
        "to": {
          "nodeId": "alarm",
          "portId": "in"
        }
      },
      {
        "id": "e27",
        "from": {
          "nodeId": "check_alarm",
          "portId": "false"
        },
        "to": {
          "nodeId": "complete_on",
          "portId": "in"
        }
      },
      {
        "id": "e28",
        "from": {
          "nodeId": "alarm",
          "portId": "out"
        },
        "to": {
          "nodeId": "busy_off",
          "portId": "in"
        }
      },
      {
        "id": "e29",
        "from": {
          "nodeId": "complete_on",
          "portId": "out"
        },
        "to": {
          "nodeId": "busy_off",
          "portId": "in"
        }
      },
      {
        "id": "e30",
        "from": {
          "nodeId": "busy_off",
          "portId": "out"
        },
        "to": {
          "nodeId": "hold",
          "portId": "in"
        }
      },
      {
        "id": "e31",
        "from": {
          "nodeId": "hold",
          "portId": "out"
        },
        "to": {
          "nodeId": "complete_off",
          "portId": "in"
        }
      },
      {
        "id": "e32",
        "from": {
          "nodeId": "complete_off",
          "portId": "out"
        },
        "to": {
          "nodeId": "done",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "alarm": {
        "position": {
          "x": 1660,
          "y": 365
        },
        "label": "참: 알람 있음"
      },
      "busy_off": {
        "position": {
          "x": 1930,
          "y": 430
        },
        "label": "BUSY 내리기(any)"
      },
      "busy_on": {
        "position": {
          "x": 310,
          "y": 105
        },
        "label": "비트 장치(B) 쓰기"
      },
      "check_alarm": {
        "position": {
          "x": 1390,
          "y": 430
        },
        "label": "다름 비교(ne)"
      },
      "check_count": {
        "position": {
          "x": 1660,
          "y": 105
        },
        "label": "숫자 비교(ge)"
      },
      "check_lot": {
        "position": {
          "x": 2200,
          "y": 105
        },
        "label": "글자 비교(eq), 합치기(any)"
      },
      "complete_off": {
        "position": {
          "x": 2470,
          "y": 430
        },
        "label": "COMPLETE 내리기"
      },
      "complete_on": {
        "position": {
          "x": 1660,
          "y": 495
        },
        "label": "거짓: COMPLETE=1"
      },
      "count": {
        "position": {
          "x": 1120,
          "y": 40
        },
        "label": "정수 2워드 쓰기"
      },
      "done": {
        "position": {
          "x": 2740,
          "y": 430
        },
        "label": "끝"
      },
      "echo": {
        "position": {
          "x": 850,
          "y": 430
        },
        "label": "값 복사(REQ → REPLY), 합치기(any)"
      },
      "got_req": {
        "position": {
          "x": 580,
          "y": 365
        },
        "label": "matched 포트"
      },
      "hold": {
        "position": {
          "x": 2200,
          "y": 430
        },
        "label": "쉬기"
      },
      "joined": {
        "position": {
          "x": 1390,
          "y": 105
        },
        "label": "두 갈래 합치기(all)"
      },
      "lot_diff": {
        "position": {
          "x": 2470,
          "y": 170
        },
        "label": "거짓"
      },
      "lot_id": {
        "position": {
          "x": 1120,
          "y": 170
        },
        "label": "글자(A) 쓰기"
      },
      "lot_same": {
        "position": {
          "x": 2470,
          "y": 40
        },
        "label": "참"
      },
      "mode": {
        "position": {
          "x": 1930,
          "y": 40
        },
        "label": "참: MODE=2"
      },
      "no_req": {
        "position": {
          "x": 580,
          "y": 495
        },
        "label": "timeout 포트"
      },
      "pause": {
        "position": {
          "x": 580,
          "y": 170
        },
        "label": "갈래 B: 쉬기"
      },
      "pressure": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "Multiplier 0.1 쓰기"
      },
      "reply_off": {
        "position": {
          "x": 1120,
          "y": 430
        },
        "label": "응답 내리기"
      },
      "reply_on": {
        "position": {
          "x": 40,
          "y": 430
        },
        "label": "블록 전체 쓰기(항목 비움)"
      },
      "run_on": {
        "position": {
          "x": 850,
          "y": 170
        },
        "label": "워드 비트 쓰기"
      },
      "small": {
        "position": {
          "x": 1930,
          "y": 170
        },
        "label": "거짓: 기록만"
      },
      "start": {
        "position": {
          "x": 40,
          "y": 105
        },
        "label": "시작 기록"
      },
      "temp": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "갈래 A: EXP 쓰기"
      },
      "wait_req": {
        "position": {
          "x": 310,
          "y": 430
        },
        "label": "값 기다리기(3초)"
      }
    },
    "edges": {}
  }
}