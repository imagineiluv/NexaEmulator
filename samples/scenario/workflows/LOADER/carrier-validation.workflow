{
  "version": "2.0",
  "metadata": {
    "id": "carrier-validation",
    "name": "수동: 캐리어 검증 요청(REQUEST_CARR_VALIDATION)",
    "description": "포트 01의 캐리어(PORT_CARR_ID_01)를 검증해 달라고 클라이언트에 알린다. 포트가 적재 상태(AVAILABLE 1)여야 한다.\n결과(RFID_IP_01: 1 OK, 2 NG)는 \"응답: 캐리어 검증 결과\"가 받는다.\n요청 값은 1초 뒤 0으로 내린다. 그래야 다음 요청의 1도 바뀐 값으로 잡힌다(클라이언트는 0을 무시한다).",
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
        "id": "loaded",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "PORT_AVAILABLE_STATE_01_BLOCK",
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
        "id": "request",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REQUEST_CARR_VALIDATION_01_BLOCK",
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
        "id": "reset",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REQUEST_CARR_VALIDATION_01_BLOCK",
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
        "id": "sent",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "검증을 요청했다. 결과는 \"응답: 캐리어 검증 결과\"에 남는다."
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
        "id": "empty",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "포트 01이 적재 상태가 아니다. 먼저 \"캐리어 투입\"을 실행한다."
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
          "nodeId": "loaded",
          "portId": "true"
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
          "nodeId": "hold",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "hold",
          "portId": "out"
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
          "nodeId": "sent",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "loaded",
          "portId": "false"
        },
        "to": {
          "nodeId": "empty",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "empty": {
        "position": {
          "x": 310,
          "y": 170
        },
        "label": "적재 상태가 아님"
      },
      "hold": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "1초"
      },
      "loaded": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "캐리어가 있나(AVAILABLE = 1)"
      },
      "request": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "검증 요청 = 1"
      },
      "reset": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "요청 내리기 = 0"
      },
      "sent": {
        "position": {
          "x": 1120,
          "y": 40
        },
        "label": "끝"
      }
    },
    "edges": {}
  }
}