{
  "version": "2.0",
  "metadata": {
    "id": "panel-input",
    "name": "수동: 패널 투입(L_PICK, 2장)",
    "description": "작업 시작(START) 뒤 로더가 캐리어에서 패널을 집는다.\nLD_CURRENT_CARR_ID_01에 포트의 캐리어 ID를 복사하고, 패널마다 REPORT_L_PICK_START_01 값을 바꾼다(1, 2).\n첫 픽에서 클라이언트가 작업을 진행 중으로 바꾼다. 예제는 패널 2장 로트 기준이다. 다음은 MAIN의 \"패널 처리\".",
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
        "id": "carrier",
        "typeId": "plc.copy",
        "joinPolicy": "all",
        "properties": {
          "fromTag": "PORT_CARR_ID_01_BLOCK",
          "tag": "LD_CURRENT_CARR_ID_01_BLOCK"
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
        "id": "pick1",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_L_PICK_START_01_BLOCK",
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
        "id": "gap",
        "typeId": "delay",
        "joinPolicy": "all",
        "properties": {
          "ms": 1000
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
        "id": "pick2",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_L_PICK_START_01_BLOCK",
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
        "id": "end",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "패널 2장을 집었다. 다음은 MAIN의 \"패널 처리\"."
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
          "nodeId": "carrier",
          "portId": "out"
        },
        "to": {
          "nodeId": "pick1",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "pick1",
          "portId": "out"
        },
        "to": {
          "nodeId": "gap",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "gap",
          "portId": "out"
        },
        "to": {
          "nodeId": "pick2",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "pick2",
          "portId": "out"
        },
        "to": {
          "nodeId": "end",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "carrier": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "투입 캐리어 ID 복사"
      },
      "end": {
        "position": {
          "x": 1120,
          "y": 40
        },
        "label": "끝"
      },
      "gap": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "1초"
      },
      "pick1": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "패널 1 픽 = 1"
      },
      "pick2": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "패널 2 픽 = 2"
      }
    },
    "edges": {}
  }
}