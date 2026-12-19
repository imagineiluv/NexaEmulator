{
  "version": "2.0",
  "metadata": {
    "id": "apc-lot-validation",
    "name": "응답: APC 로트 검증(RESULT_LOT_VALIDATION_APC 3 → 1/2)",
    "description": "APC 레시피를 받은 뒤 클라이언트가 RESULT_LOT_VALIDATION_APC에 3을 쓰면 돈다. 1(OK)이면 클라이언트가 호스트에 받았다고 답하고, 2(NG)면 거절한다.\n예제는 LOT_NO가 LOT-NG면 NG로 답한다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "eq",
          "source": "client",
          "tag": "RESULT_LOT_VALIDATION_APC_BLOCK",
          "value": "3"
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
        "id": "is_ng",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "LOT_NO_BLOCK",
          "value": "LOT-NG"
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
        "id": "ng",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "RESULT_LOT_VALIDATION_APC_BLOCK",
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
        "id": "ok",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "RESULT_LOT_VALIDATION_APC_BLOCK",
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
          "nodeId": "is_ng",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "is_ng",
          "portId": "true"
        },
        "to": {
          "nodeId": "ng",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "is_ng",
          "portId": "false"
        },
        "to": {
          "nodeId": "ok",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "is_ng": {
        "position": {
          "x": 310,
          "y": 102
        },
        "label": "LOT_NO = LOT-NG?"
      },
      "ng": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "NG = 2"
      },
      "ok": {
        "position": {
          "x": 580,
          "y": 164
        },
        "label": "OK = 1"
      },
      "read": {
        "position": {
          "x": 40,
          "y": 102
        },
        "label": "로트 확인(0.5초)"
      }
    },
    "edges": {}
  }
}