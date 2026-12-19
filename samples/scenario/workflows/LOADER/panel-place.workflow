{
  "version": "2.0",
  "metadata": {
    "id": "panel-place",
    "name": "수동: 패널 놓기(L_PLACE, 2장)",
    "description": "로더가 집은 패널을 설비에 놓는다. 패널마다 REPORT_L_PLACE_START_01 값을 바꾼다(1, 2. 0은 무시. 답은 없다).\n클라이언트는 원격 모드에서만 처리하고, 패널 ID는 MAIN의 CIM_READED_PANELID01(클라이언트가 바코드 결과로 쓴 값)에서 읽는다.\n\"패널 투입\" 뒤, MAIN의 \"패널 처리\" 전에 실행한다.",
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
        "id": "place1",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_L_PLACE_START_01_BLOCK",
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
        "id": "place2",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_L_PLACE_START_01_BLOCK",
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
          "message": "패널 2장을 놓았다. 다음은 MAIN의 \"패널 처리\"."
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
          "nodeId": "place1",
          "portId": "out"
        },
        "to": {
          "nodeId": "gap",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "gap",
          "portId": "out"
        },
        "to": {
          "nodeId": "place2",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "place2",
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
      "end": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "끝"
      },
      "gap": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "1초"
      },
      "place1": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "패널 1 놓기 = 1"
      },
      "place2": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "패널 2 놓기 = 2"
      }
    },
    "edges": {}
  }
}