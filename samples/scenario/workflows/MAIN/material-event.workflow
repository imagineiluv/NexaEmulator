{
  "version": "2.0",
  "metadata": {
    "id": "material-event",
    "name": "수동: 자재 장착 ↔ 해제(MATERIAL_STATE_01)",
    "description": "누를 때마다 자재 01을 장착(1)과 해제(2) 사이로 바꾼다. 장착할 때는 ID·종류·위치·수량을 먼저 쓰고 MATERIAL_STATE_01을 마지막에 쓴다(0은 무시).\n클라이언트는 호스트에 장착·해제를 보고하고, 결과를 MATERIAL_RESULT_CODE_01(0 OK, 1 NG, 2 시간 초과)에 쓴 뒤 RESULT_MATERIAL_EVENT_01을 하나 늘린다.\n10초 동안 그 값이 바뀌기를 기다린다(기다리기 시작할 때의 값과 비교한다).",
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
        "id": "kitted",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "MATERIAL_STATE_01_BLOCK",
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
        "id": "dekit",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "MATERIAL_STATE_01_BLOCK",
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
        "id": "id",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "MATERIAL_ID_01_BLOCK",
          "value": "MAT-0001"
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
        "id": "type",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "MATERIAL_TYPE_01_BLOCK",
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
        "id": "position",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "MATERIAL_POSITION_01_BLOCK",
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
        "id": "qty",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "MATERIAL_PRODUCT_QTY_01_BLOCK",
          "value": "100"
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
        "id": "kit",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "MATERIAL_STATE_01_BLOCK",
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
        "id": "result",
        "typeId": "plc.wait",
        "joinPolicy": "any",
        "properties": {
          "op": "ne",
          "tag": "RESULT_MATERIAL_EVENT_01_BLOCK",
          "timeoutMs": 10000,
          "value": "{RESULT_MATERIAL_EVENT_01_BLOCK}"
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
        "id": "ok",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "MATERIAL_RESULT_CODE_01_BLOCK",
          "value": "0"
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
        "id": "passed",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "자재 결과 OK: {MATERIAL_ID_01_BLOCK} 상태 {MATERIAL_STATE_01_BLOCK}."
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
        "id": "failed",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "자재 결과 NG 또는 시간 초과: 코드 {MATERIAL_RESULT_CODE_01_BLOCK}."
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
        "id": "late",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "10초 안에 클라이언트가 결과를 쓰지 않았다."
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
          "nodeId": "kitted",
          "portId": "true"
        },
        "to": {
          "nodeId": "dekit",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "dekit",
          "portId": "out"
        },
        "to": {
          "nodeId": "result",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "kitted",
          "portId": "false"
        },
        "to": {
          "nodeId": "id",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "id",
          "portId": "out"
        },
        "to": {
          "nodeId": "type",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "type",
          "portId": "out"
        },
        "to": {
          "nodeId": "position",
          "portId": "in"
        }
      },
      {
        "id": "e6",
        "from": {
          "nodeId": "position",
          "portId": "out"
        },
        "to": {
          "nodeId": "qty",
          "portId": "in"
        }
      },
      {
        "id": "e7",
        "from": {
          "nodeId": "qty",
          "portId": "out"
        },
        "to": {
          "nodeId": "kit",
          "portId": "in"
        }
      },
      {
        "id": "e8",
        "from": {
          "nodeId": "kit",
          "portId": "out"
        },
        "to": {
          "nodeId": "result",
          "portId": "in"
        }
      },
      {
        "id": "e9",
        "from": {
          "nodeId": "result",
          "portId": "matched"
        },
        "to": {
          "nodeId": "ok",
          "portId": "in"
        }
      },
      {
        "id": "e10",
        "from": {
          "nodeId": "ok",
          "portId": "true"
        },
        "to": {
          "nodeId": "passed",
          "portId": "in"
        }
      },
      {
        "id": "e11",
        "from": {
          "nodeId": "ok",
          "portId": "false"
        },
        "to": {
          "nodeId": "failed",
          "portId": "in"
        }
      },
      {
        "id": "e12",
        "from": {
          "nodeId": "result",
          "portId": "timeout"
        },
        "to": {
          "nodeId": "late",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "dekit": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "참: 해제 = 2"
      },
      "failed": {
        "position": {
          "x": 2200,
          "y": 164
        },
        "label": "NG"
      },
      "id": {
        "position": {
          "x": 310,
          "y": 164
        },
        "label": "거짓: 자재 ID = MAT-0001"
      },
      "kit": {
        "position": {
          "x": 1390,
          "y": 102
        },
        "label": "장착 = 1"
      },
      "kitted": {
        "position": {
          "x": 40,
          "y": 102
        },
        "label": "지금 장착(1)인가"
      },
      "late": {
        "position": {
          "x": 1930,
          "y": 164
        },
        "label": "timeout"
      },
      "ok": {
        "position": {
          "x": 1930,
          "y": 40
        },
        "label": "결과 OK(0)인가"
      },
      "passed": {
        "position": {
          "x": 2200,
          "y": 40
        },
        "label": "OK"
      },
      "position": {
        "position": {
          "x": 850,
          "y": 102
        },
        "label": "위치 = 1"
      },
      "qty": {
        "position": {
          "x": 1120,
          "y": 102
        },
        "label": "수량 = 100"
      },
      "result": {
        "position": {
          "x": 1660,
          "y": 102
        },
        "label": "결과 기다리기(10초, any)"
      },
      "type": {
        "position": {
          "x": 580,
          "y": 102
        },
        "label": "종류 = 1(내구재)"
      }
    },
    "edges": {}
  }
}