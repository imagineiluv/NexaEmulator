{
  "version": "2.0",
  "metadata": {
    "id": "loader-input-resume",
    "name": "수동: 로더 투입 재개(LOADER_INPUT_RESUME 1 → 0)",
    "description": "APC를 쓰는 설비에서 멈췄던 로더 투입을 다시 시작한다고 알린다.\n클라이언트는 HOST_CMD_LOT_ID의 로트로 호스트에 작업 재개를 보고하고 LOADER_INPUT_RESUME을 0으로 내린다. 10초 안에 내려오지 않으면 설비가 직접 내린다.",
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
        "id": "request",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "LOADER_INPUT_RESUME_BLOCK",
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
        "id": "wait",
        "typeId": "plc.wait",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "LOADER_INPUT_RESUME_BLOCK",
          "timeoutMs": 10000,
          "value": "0"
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
        "id": "accepted",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "클라이언트가 재개를 받고 0으로 내렸다."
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
        "id": "reset",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "LOADER_INPUT_RESUME_BLOCK",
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
        "id": "ignored",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "클라이언트가 10초 안에 내리지 않아 설비가 내렸다."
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
          "nodeId": "request",
          "portId": "out"
        },
        "to": {
          "nodeId": "wait",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "wait",
          "portId": "matched"
        },
        "to": {
          "nodeId": "accepted",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "wait",
          "portId": "timeout"
        },
        "to": {
          "nodeId": "reset",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "reset",
          "portId": "out"
        },
        "to": {
          "nodeId": "ignored",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "accepted": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "받음"
      },
      "ignored": {
        "position": {
          "x": 850,
          "y": 102
        },
        "label": "받지 않음"
      },
      "request": {
        "position": {
          "x": 40,
          "y": 102
        },
        "label": "재개 = 1"
      },
      "reset": {
        "position": {
          "x": 580,
          "y": 164
        },
        "label": "설비가 직접 내리기 = 0"
      },
      "wait": {
        "position": {
          "x": 310,
          "y": 102
        },
        "label": "클라이언트가 0으로 내리기(10초)"
      }
    },
    "edges": {}
  }
}