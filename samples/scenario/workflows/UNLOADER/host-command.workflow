{
  "version": "2.0",
  "metadata": {
    "id": "host-command",
    "name": "응답: 호스트 명령(HOST_CMD_REQUEST 1 → 0)",
    "description": "언로더에도 호스트 명령이 온다: 언로더 취소(HOST_CMD_TYPE 9), 캐리어 검증 중 클라이언트가 스스로 내는 명령(1, 3. 데이터 없이) 등.\n0.3초 뒤 HOST_CMD_REQUEST를 0으로 내려 받았다고 알린다. HOST_CMD_TYPE과 HOST_CMD_LOT_ID는 건드리지 않는다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "eq",
          "source": "client",
          "tag": "HOST_CMD_REQUEST_BLOCK",
          "value": "1",
          "whileRunning": "queue"
        }
      }
    }
  },
  "graph": {
    "nodes": [
      {
        "id": "read",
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
        "id": "is_cancel",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "HOST_CMD_TYPE_BLOCK",
          "value": "9"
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
        "id": "cancel",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "언로더 취소: 캐리어 {HOST_CMD_CARRIER_ID_01_BLOCK}, 로트 {HOST_CMD_LOT_ID_BLOCK}."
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
        "id": "other",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "명령 {HOST_CMD_TYPE_BLOCK}: 받았다고만 알린다."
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
        "id": "reply",
        "typeId": "plc.write",
        "joinPolicy": "any",
        "properties": {
          "tag": "HOST_CMD_REQUEST_BLOCK",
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
      }
    ],
    "edges": [
      {
        "id": "e1",
        "from": {
          "nodeId": "read",
          "portId": "out"
        },
        "to": {
          "nodeId": "is_cancel",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "is_cancel",
          "portId": "true"
        },
        "to": {
          "nodeId": "cancel",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "cancel",
          "portId": "out"
        },
        "to": {
          "nodeId": "reply",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "is_cancel",
          "portId": "false"
        },
        "to": {
          "nodeId": "other",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "other",
          "portId": "out"
        },
        "to": {
          "nodeId": "reply",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "cancel": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "취소"
      },
      "is_cancel": {
        "position": {
          "x": 310,
          "y": 102
        },
        "label": "언로더 취소(9)?"
      },
      "other": {
        "position": {
          "x": 580,
          "y": 164
        },
        "label": "다른 명령"
      },
      "read": {
        "position": {
          "x": 40,
          "y": 102
        },
        "label": "명령 읽기(0.3초)"
      },
      "reply": {
        "position": {
          "x": 850,
          "y": 102
        },
        "label": "받음 = 0(any)"
      }
    },
    "edges": {}
  }
}