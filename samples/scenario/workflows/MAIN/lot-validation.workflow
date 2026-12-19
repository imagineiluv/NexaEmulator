{
  "version": "2.0",
  "metadata": {
    "id": "lot-validation",
    "name": "응답: 로트 검증(RESULT_LOT_VALIDATION 3 → 1/2)",
    "description": "레시피 확인 뒤 클라이언트가 RESULT_LOT_VALIDATION에 3을 쓰면 돈다. 1(OK)이면 작업 시작이 이어지고 2(NG)면 거절된다.\n예제는 LOT_NO가 LOT-NG면 NG로 답한다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "eq",
          "source": "client",
          "tag": "RESULT_LOT_VALIDATION_BLOCK",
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
          "tag": "RESULT_LOT_VALIDATION_BLOCK",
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
          "tag": "RESULT_LOT_VALIDATION_BLOCK",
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
          "y": 40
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
          "y": 170
        },
        "label": "OK = 1"
      },
      "read": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "로트 확인(0.5초)"
      }
    },
    "edges": {}
  }
}