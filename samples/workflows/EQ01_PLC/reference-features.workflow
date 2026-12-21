{
  "version": "2.0",
  "metadata": {
    "id": "reference",
    "name": "참고: 워크플로우 기능 모음",
    "description": "워크플로우에 쓸 수 있는 기능을 한 번씩 써 본 참고용이다. 화면에서 \"실행\"으로 돌리고 진행 탭에서 노드 순서를 본다.\n- 노드: 값 쓰기(항목 하나, 블록 전체), 값 확인(숫자 ge, 글자 eq, ne), 값 기다리기(matched/timeout), 값 복사, 기다리기, 기록.\n- 자리표시: 값과 기록 내용에 {태그.항목}을 넣으면 그 항목의 지금 값으로, {태그.항목+1}은 1을 더한 값으로, {태그.항목+1%}는 더한 값이 항목 폭을 넘으면 돌아간 값으로 바뀐다(lot_same, done 기록). 응답에 요청 값을 돌려줄 때 쓴다.\n- 값 모양: 비트 장치(B), 워드 비트(W1000.1), 정수 2워드, EXP, Multiplier 0.1, 글자(A).\n- 흐름: 한 노드에서 두 갈래로 나가면 동시에 돈다. 두 갈래를 모두 기다릴 때는 joinPolicy all, 참/거짓처럼 한쪽만 오는 갈래를 합칠 때는 any.\n- 여러 조건(아래 줄 ①~⑤): 노드 하나에 \"함께 볼 조건\"(;로 나눔)과 \"조건 묶기\"(모두·하나라도)를 적으면 여러 태그를 한 번에 본다(①③④). 갈래마다 다른 일을 하려면 값 확인을 이어 붙인다. false로 이으면 '또는'(②), true로 이으면 '그리고'다. 값 기다리기에 적으면 묶은 조건이 같은 순간에 맞을 때까지 기다린다. 쓰기 트리거에도 같은 칸이 있다.\n- 트리거: 이 파일은 수동(실행 중에 또 누르면 끝난 뒤 이어서). 다른 트리거는 startup(장치 시작), interval(간격), write(클라이언트가 블록에 쓸 때) — samples의 다른 워크플로우를 본다.\n- 되돌아가는 연결은 만들 수 없다. 반복할 부분은 다른 워크플로우로 두고 반복(flow.repeat)·호출(flow.call) 노드로 부른다. 변수·무작위·반복·호출은 '참고: 변수·무작위·반복·호출'(reference-flow)을 본다.",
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
          "tag": "EQ_SIGNAL",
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
          "tag": "PROCESS_DATA",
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
          "tag": "PROCESS_DATA",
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
          "tag": "PROCESS_DATA",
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
          "tag": "EQ_STATUS",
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
          "tag": "LOT_START_REQ",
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
          "tag": "PROCESS_DATA",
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
          "tag": "EQ_STATUS",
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
          "tag": "LOT_START_REQ",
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
          "message": "로트 ID가 맞다: {LOT_START_REQ.LOT_ID}. 값에 {{태그.항목}}을 넣으면 지금 값으로 바뀐다."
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
          "tag": "LOT_START_REPLY",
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
          "tag": "LOT_START_REQ",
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
          "fromTag": "LOT_START_REQ",
          "item": "REPLY",
          "tag": "LOT_START_REPLY"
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
          "tag": "LOT_START_REPLY",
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
          "tag": "EQ_STATUS",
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
          "tag": "EQ_SIGNAL",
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
          "tag": "EQ_SIGNAL",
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
          "tag": "EQ_SIGNAL",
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
        "joinPolicy": "any",
        "properties": {
          "message": "참고 워크플로우가 끝났다. COUNT {PROCESS_DATA.COUNT}, 하나 더하면 {PROCESS_DATA.COUNT+1}, 폭에 맞춰 돌리면 {PROCESS_DATA.COUNT+1%}, 중괄호 글자는 {{ }}."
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
        "id": "and_run",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "also": "EQ_STATUS.RUN = 1",
          "item": "MODE",
          "op": "eq",
          "tag": "EQ_STATUS",
          "value": "2"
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
        "id": "and_ok",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "MODE=2 그리고 RUN=1이다. 조건 묶기가 모두이면 함께 볼 조건까지 다 맞아야 true로 나간다."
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
        "id": "and_ng",
        "typeId": "log",
        "joinPolicy": "any",
        "properties": {
          "message": "MODE=2 그리고 RUN=1이 아니다."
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
        "id": "or_alarm",
        "typeId": "plc.check",
        "joinPolicy": "any",
        "properties": {
          "item": "ALARM_CODE",
          "op": "ne",
          "tag": "EQ_STATUS",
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
        "id": "or_busy",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "item": "BUSY",
          "op": "eq",
          "tag": "EQ_SIGNAL",
          "value": "1"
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
        "id": "or_ok",
        "typeId": "log",
        "joinPolicy": "any",
        "properties": {
          "message": "ALARM_CODE≠0 또는 BUSY=1이다."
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
        "id": "or_ng",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "ALARM_CODE=0이고 BUSY=0이다. 값 확인을 false 포트로 이어 붙이면 '또는'이 된다."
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
        "id": "also_all",
        "typeId": "plc.check",
        "joinPolicy": "any",
        "properties": {
          "also": "EQ_STATUS.RUN = 1; EQ_SIGNAL.COMPLETE = 0; LOT_START_REPLY.REPLY = {LOT_START_REQ.REQ}",
          "item": "MODE",
          "op": "eq",
          "tag": "EQ_STATUS",
          "value": "2"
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
        "id": "all_yes",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "MODE=2, RUN=1, COMPLETE=0이고 REPLY가 REQ와 같다(노드 하나에 조건 넷)."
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
        "id": "all_no",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "함께 볼 조건 가운데 거짓이 있다. 진행 기록에 조건마다 값이 남는다."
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
        "id": "also_any",
        "typeId": "plc.check",
        "joinPolicy": "any",
        "properties": {
          "also": "EQ_SIGNAL.BUSY = 1; PROCESS_DATA.COUNT >= 70000",
          "item": "ALARM_CODE",
          "match": "any",
          "op": "ne",
          "tag": "EQ_STATUS",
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
        "id": "any_yes",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "ALARM_CODE≠0, BUSY=1, COUNT≥70000 가운데 하나 이상이 참이다."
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
        "id": "any_no",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "셋 다 거짓이다."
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
        "id": "wait_both",
        "typeId": "plc.wait",
        "joinPolicy": "any",
        "properties": {
          "also": "EQ_STATUS.MODE = 1",
          "item": "REQ",
          "op": "eq",
          "tag": "LOT_START_REQ",
          "timeoutMs": 1500,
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
        "id": "both_came",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "REQ=1 그리고 MODE=1이 같은 순간에 맞았다. 태그 탭에서 MODE를 1로 바꾼 뒤 REQ를 1로 바꾸면 이쪽으로 온다."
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
        "id": "both_late",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "1.5초 안에 REQ=1 그리고 MODE=1이 함께 오지 않았다."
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
        "id": "read_all",
        "typeId": "plc.read",
        "joinPolicy": "all",
        "properties": {
          "reads": "mode = EQ_STATUS.MODE\nreq_ = LOT_START_REQ.*"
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
        "id": "read_log",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "한 번에 읽은 값: 모드 {$mode}, 로트 {$req_LOT_ID}, 수량 {$req_QTY}"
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
          "nodeId": "and_run",
          "portId": "in"
        }
      },
      {
        "id": "e35",
        "from": {
          "nodeId": "and_run",
          "portId": "true"
        },
        "to": {
          "nodeId": "and_ok",
          "portId": "in"
        }
      },
      {
        "id": "e36",
        "from": {
          "nodeId": "and_run",
          "portId": "false"
        },
        "to": {
          "nodeId": "and_ng",
          "portId": "in"
        }
      },
      {
        "id": "e37",
        "from": {
          "nodeId": "and_ok",
          "portId": "out"
        },
        "to": {
          "nodeId": "or_alarm",
          "portId": "in"
        }
      },
      {
        "id": "e38",
        "from": {
          "nodeId": "and_ng",
          "portId": "out"
        },
        "to": {
          "nodeId": "or_alarm",
          "portId": "in"
        }
      },
      {
        "id": "e39",
        "from": {
          "nodeId": "or_alarm",
          "portId": "true"
        },
        "to": {
          "nodeId": "or_ok",
          "portId": "in"
        }
      },
      {
        "id": "e40",
        "from": {
          "nodeId": "or_alarm",
          "portId": "false"
        },
        "to": {
          "nodeId": "or_busy",
          "portId": "in"
        }
      },
      {
        "id": "e41",
        "from": {
          "nodeId": "or_busy",
          "portId": "true"
        },
        "to": {
          "nodeId": "or_ok",
          "portId": "in"
        }
      },
      {
        "id": "e42",
        "from": {
          "nodeId": "or_busy",
          "portId": "false"
        },
        "to": {
          "nodeId": "or_ng",
          "portId": "in"
        }
      },
      {
        "id": "e43",
        "from": {
          "nodeId": "or_ok",
          "portId": "out"
        },
        "to": {
          "nodeId": "also_all",
          "portId": "in"
        }
      },
      {
        "id": "e44",
        "from": {
          "nodeId": "or_ng",
          "portId": "out"
        },
        "to": {
          "nodeId": "also_all",
          "portId": "in"
        }
      },
      {
        "id": "e45",
        "from": {
          "nodeId": "also_all",
          "portId": "true"
        },
        "to": {
          "nodeId": "all_yes",
          "portId": "in"
        }
      },
      {
        "id": "e46",
        "from": {
          "nodeId": "also_all",
          "portId": "false"
        },
        "to": {
          "nodeId": "all_no",
          "portId": "in"
        }
      },
      {
        "id": "e47",
        "from": {
          "nodeId": "all_yes",
          "portId": "out"
        },
        "to": {
          "nodeId": "also_any",
          "portId": "in"
        }
      },
      {
        "id": "e48",
        "from": {
          "nodeId": "all_no",
          "portId": "out"
        },
        "to": {
          "nodeId": "also_any",
          "portId": "in"
        }
      },
      {
        "id": "e49",
        "from": {
          "nodeId": "also_any",
          "portId": "true"
        },
        "to": {
          "nodeId": "any_yes",
          "portId": "in"
        }
      },
      {
        "id": "e50",
        "from": {
          "nodeId": "also_any",
          "portId": "false"
        },
        "to": {
          "nodeId": "any_no",
          "portId": "in"
        }
      },
      {
        "id": "e51",
        "from": {
          "nodeId": "any_yes",
          "portId": "out"
        },
        "to": {
          "nodeId": "wait_both",
          "portId": "in"
        }
      },
      {
        "id": "e52",
        "from": {
          "nodeId": "any_no",
          "portId": "out"
        },
        "to": {
          "nodeId": "wait_both",
          "portId": "in"
        }
      },
      {
        "id": "e53",
        "from": {
          "nodeId": "wait_both",
          "portId": "matched"
        },
        "to": {
          "nodeId": "both_came",
          "portId": "in"
        }
      },
      {
        "id": "e54",
        "from": {
          "nodeId": "wait_both",
          "portId": "timeout"
        },
        "to": {
          "nodeId": "both_late",
          "portId": "in"
        }
      },
      {
        "id": "e55",
        "from": {
          "nodeId": "both_came",
          "portId": "out"
        },
        "to": {
          "nodeId": "done",
          "portId": "in"
        }
      },
      {
        "id": "e56",
        "from": {
          "nodeId": "both_late",
          "portId": "out"
        },
        "to": {
          "nodeId": "done",
          "portId": "in"
        }
      },
      {
        "id": "e57",
        "from": {
          "nodeId": "done",
          "portId": "out"
        },
        "to": {
          "nodeId": "read_all",
          "portId": "in"
        }
      },
      {
        "id": "e58",
        "from": {
          "nodeId": "read_all",
          "portId": "out"
        },
        "to": {
          "nodeId": "read_log",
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
      "all_no": {
        "position": {
          "x": 1930,
          "y": 865
        },
        "label": "③ 하나라도 거짓"
      },
      "all_yes": {
        "position": {
          "x": 1930,
          "y": 735
        },
        "label": "③ 모두 참"
      },
      "also_all": {
        "position": {
          "x": 1660,
          "y": 800
        },
        "label": "여러 조건 ③ 함께 볼 조건(모두), 다른 태그와 비교, 합치기(any)"
      },
      "also_any": {
        "position": {
          "x": 2200,
          "y": 800
        },
        "label": "여러 조건 ④ 함께 볼 조건(하나라도), 합치기(any)"
      },
      "and_ng": {
        "position": {
          "x": 580,
          "y": 865
        },
        "label": "① 하나라도 거짓"
      },
      "and_ok": {
        "position": {
          "x": 580,
          "y": 735
        },
        "label": "① 둘 다 참"
      },
      "and_run": {
        "position": {
          "x": 310,
          "y": 800
        },
        "label": "여러 조건 ① 한 노드에서 그리고: MODE=2, RUN=1?"
      },
      "any_no": {
        "position": {
          "x": 2470,
          "y": 865
        },
        "label": "④ 모두 거짓"
      },
      "any_yes": {
        "position": {
          "x": 2470,
          "y": 735
        },
        "label": "④ 하나라도 참"
      },
      "both_came": {
        "position": {
          "x": 3010,
          "y": 735
        },
        "label": "⑤ matched: 같은 순간에 둘 다"
      },
      "both_late": {
        "position": {
          "x": 3010,
          "y": 865
        },
        "label": "⑤ timeout"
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
          "x": 3280,
          "y": 800
        },
        "label": "끝"
      },
      "read_all": {
        "position": {
          "x": 3550,
          "y": 800
        },
        "label": "여러 값을 변수로 읽기"
      },
      "read_log": {
        "position": {
          "x": 3820,
          "y": 800
        },
        "label": "읽은 변수 쓰기"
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
      "or_alarm": {
        "position": {
          "x": 850,
          "y": 800
        },
        "label": "여러 조건 ② 이어 붙이기(또는): ALARM_CODE≠0? 합치기(any)"
      },
      "or_busy": {
        "position": {
          "x": 1120,
          "y": 865
        },
        "label": "② 또는 BUSY=1? (false로 잇는다)"
      },
      "or_ng": {
        "position": {
          "x": 1390,
          "y": 865
        },
        "label": "② 둘 다 거짓"
      },
      "or_ok": {
        "position": {
          "x": 1390,
          "y": 735
        },
        "label": "② 하나라도 참, 합치기(any)"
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
      "wait_both": {
        "position": {
          "x": 2740,
          "y": 800
        },
        "label": "여러 조건 ⑤ 함께 기다리기(모두, 1.5초), 합치기(any)"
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