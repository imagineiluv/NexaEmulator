{
  "version": "2.0",
  "metadata": {
    "id": "alarm",
    "name": "수동: 알람 발생 → 해제(ALM_MAIN_TEMP_HIGH)",
    "description": "ALM_으로 시작하는 항목에 1을 쓰면 알람 발생, 0이면 해제다. 클라이언트는 항목 이름을 알람 ID로 찾는다.\n실제 MAP에서는 그 설비의 알람 블록 이름으로 바꿔 쓴다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "on": "manual"
        }
      }
    }
  },
  "graph": {
    "nodes": [
      {
        "id": "set",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "ALM_MAIN_TEMP_HIGH_BLOCK",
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
        "id": "hold",
        "typeId": "delay",
        "joinPolicy": "all",
        "properties": {
          "ms": 5000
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
        "id": "clear",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "ALM_MAIN_TEMP_HIGH_BLOCK",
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
        "id": "end",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "알람을 냈다가 해제했다."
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
          "nodeId": "set",
          "portId": "out"
        },
        "to": {
          "nodeId": "hold",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "hold",
          "portId": "out"
        },
        "to": {
          "nodeId": "clear",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "clear",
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
      "clear": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "알람 해제 = 0"
      },
      "end": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "끝"
      },
      "hold": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "5초"
      },
      "set": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "알람 발생 = 1"
      }
    },
    "edges": {}
  }
}