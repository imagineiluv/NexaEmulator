{
  "version": "2.0",
  "metadata": {
    "id": "equipment-pause",
    "name": "수동: 설비가 일시 정지 요청(EQP_CMD 5)",
    "description": "설비 쪽에서 일시 정지를 요청한다(EQP_CMD_TYPE 5, EQP_CMD_REQUEST 1).\n진행 중인 작업이 있으면 클라이언트가 처리하고 EQP_CMD_REQUEST를 0으로 내린다.\n10초 안에 내려오지 않으면(작업이 없거나 조건이 맞지 않음) 설비가 직접 0으로 내린다. 재개는 \"설비가 재개 요청\"을 실행한다.",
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
        "id": "type",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EQP_CMD_TYPE_BLOCK",
          "value": "5"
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
        "id": "request",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EQP_CMD_REQUEST_BLOCK",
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
          "tag": "EQP_CMD_REQUEST_BLOCK",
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
          "message": "클라이언트가 요청을 처리하고 0으로 내렸다."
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
          "tag": "EQP_CMD_REQUEST_BLOCK",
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
          "message": "클라이언트가 10초 안에 처리하지 않아 설비가 내렸다."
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
          "nodeId": "type",
          "portId": "out"
        },
        "to": {
          "nodeId": "request",
          "portId": "in"
        }
      },
      {
        "id": "e2",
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
        "id": "e3",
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
        "id": "e4",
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
        "id": "e5",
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
          "x": 850,
          "y": 40
        },
        "label": "받음"
      },
      "ignored": {
        "position": {
          "x": 1120,
          "y": 170
        },
        "label": "받지 않음"
      },
      "request": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "요청 = 1"
      },
      "reset": {
        "position": {
          "x": 850,
          "y": 170
        },
        "label": "설비가 직접 내리기 = 0"
      },
      "type": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "명령 = 5(PAUSE)"
      },
      "wait": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "클라이언트가 0으로 내리기(10초)"
      }
    },
    "edges": {}
  }
}