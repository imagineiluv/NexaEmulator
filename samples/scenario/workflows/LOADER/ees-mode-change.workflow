{
  "version": "2.0",
  "metadata": {
    "id": "ees-mode-change",
    "name": "응답: EES 모드 바꾸기(EES_MODE_CHG_REQUEST 1 → 0)",
    "description": "클라이언트 화면에서 EES 모드를 바꾸면 바랄 모드를 EES_MODE_CIM에 쓰고 0.1초 뒤 EES_MODE_CHG_REQUEST에 1을 쓴다. 15초 안에 모든 장치가 답해야 한다.\n바랄 모드(0 오프라인, 1 로컬, 2 원격)를 EES_MODE에 먼저 쓰고 요청을 0으로 내린다. 모르는 값이면 2(거절)로 답한다.\nEES_MODE_CIM은 예제의 이름이다. 실제 블록 이름은 클라이언트 MAP을 따르므로 copy 노드의 읽을 블록을 바꾼다(README).",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "eq",
          "source": "client",
          "tag": "EES_MODE_CHG_REQUEST_BLOCK",
          "value": "1"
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
        "id": "valid",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "le",
          "tag": "EES_MODE_CIM_BLOCK",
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
        "id": "apply",
        "typeId": "plc.copy",
        "joinPolicy": "all",
        "properties": {
          "fromTag": "EES_MODE_CIM_BLOCK",
          "tag": "EES_MODE_BLOCK"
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
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EES_MODE_CHG_REQUEST_BLOCK",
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
        "id": "reject",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EES_MODE_CHG_REQUEST_BLOCK",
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
          "nodeId": "valid",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "valid",
          "portId": "true"
        },
        "to": {
          "nodeId": "apply",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "apply",
          "portId": "out"
        },
        "to": {
          "nodeId": "done",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "valid",
          "portId": "false"
        },
        "to": {
          "nodeId": "reject",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "apply": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "EES 모드 ← 바랄 모드"
      },
      "done": {
        "position": {
          "x": 850,
          "y": 102
        },
        "label": "요청 = 0(바꿈)"
      },
      "read": {
        "position": {
          "x": 40,
          "y": 102
        },
        "label": "요청 읽기(0.3초)"
      },
      "reject": {
        "position": {
          "x": 580,
          "y": 164
        },
        "label": "요청 = 2(거절)"
      },
      "valid": {
        "position": {
          "x": 310,
          "y": 102
        },
        "label": "바랄 모드가 0~2인가"
      }
    },
    "edges": {}
  }
}