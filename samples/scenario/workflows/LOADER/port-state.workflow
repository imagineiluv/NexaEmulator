{
  "version": "2.0",
  "metadata": {
    "id": "port-state",
    "name": "수동: 포트 고장 ↔ 복구(PORT_AVAILABLE_STATE 2)",
    "description": "누를 때마다 포트 01을 고장(2)으로 바꾸거나 되돌린다. 클라이언트는 2로 바뀌거나 2에서 돌아올 때만 호스트에 포트 상태 변경을 보고한다.\n되돌릴 때 캐리어가 있으면(PORT_EVENT_TYPE_01이 2 투입 완료 또는 3 배출 요청) 1, 없으면 0으로 쓴다(함께 볼 조건, 하나라도).\n언로더 포트에 쓰려면 이 파일을 UNLOADER 폴더에 복사한다.",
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
        "id": "is_down",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "PORT_AVAILABLE_STATE_01_BLOCK",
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
        "id": "down",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_AVAILABLE_STATE_01_BLOCK",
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
        "id": "loaded",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "also": "PORT_EVENT_TYPE_01_BLOCK = 3",
          "match": "any",
          "op": "eq",
          "tag": "PORT_EVENT_TYPE_01_BLOCK",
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
        "id": "up_loaded",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_AVAILABLE_STATE_01_BLOCK",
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
        "id": "up_empty",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_AVAILABLE_STATE_01_BLOCK",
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
        "id": "done",
        "typeId": "log",
        "joinPolicy": "any",
        "properties": {
          "message": "포트 상태 = {PORT_AVAILABLE_STATE_01_BLOCK}."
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
          "nodeId": "is_down",
          "portId": "false"
        },
        "to": {
          "nodeId": "down",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "down",
          "portId": "out"
        },
        "to": {
          "nodeId": "done",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "is_down",
          "portId": "true"
        },
        "to": {
          "nodeId": "loaded",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "loaded",
          "portId": "true"
        },
        "to": {
          "nodeId": "up_loaded",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "up_loaded",
          "portId": "out"
        },
        "to": {
          "nodeId": "done",
          "portId": "in"
        }
      },
      {
        "id": "e6",
        "from": {
          "nodeId": "loaded",
          "portId": "false"
        },
        "to": {
          "nodeId": "up_empty",
          "portId": "in"
        }
      },
      {
        "id": "e7",
        "from": {
          "nodeId": "up_empty",
          "portId": "out"
        },
        "to": {
          "nodeId": "done",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "done": {
        "position": {
          "x": 850,
          "y": 102
        },
        "label": "끝(any)"
      },
      "down": {
        "position": {
          "x": 310,
          "y": 164
        },
        "label": "거짓: 고장 = 2"
      },
      "is_down": {
        "position": {
          "x": 40,
          "y": 102
        },
        "label": "지금 고장(2)인가"
      },
      "loaded": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "참: 캐리어 있나(EVENT_TYPE 2 또는 3)"
      },
      "up_empty": {
        "position": {
          "x": 580,
          "y": 164
        },
        "label": "복구: 비어 있음 = 0"
      },
      "up_loaded": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "복구: 있음 = 1"
      }
    },
    "edges": {}
  }
}