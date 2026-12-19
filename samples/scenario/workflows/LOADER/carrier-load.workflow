{
  "version": "2.0",
  "metadata": {
    "id": "carrier-load",
    "name": "수동: 캐리어 투입(LOAD_REQUEST → LOAD_COMPLETE)",
    "description": "로더 포트 01에 캐리어가 들어온다. 이벤트마다 CARR_ID, AVAILABLE, EVENT_TYPE을 먼저 쓰고 PORT_MOVE_REQUEST를 마지막에 쓴다.\nPORT_MOVE_REQUEST는 값이 바뀌어야 이벤트로 잡히므로 이벤트 번호(1 LOAD_REQUEST, 2 LOAD_COMPLETE, 3 UNLOAD_REQUEST, 4 UNLOAD_COMPLETE)를 그대로 쓴다.\n캐리어 ID를 바꾸려면 done_carr 노드의 값을 고친다.",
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
        "id": "req_carr",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_CARR_ID_01_BLOCK"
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
        "id": "req_avail",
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
        "id": "req_event",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_EVENT_TYPE_01_BLOCK",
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
        "id": "req_move",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_MOVE_REQUEST_01_BLOCK",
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
        "id": "carry",
        "typeId": "delay",
        "joinPolicy": "all",
        "properties": {
          "ms": 2000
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
        "id": "done_carr",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_CARR_ID_01_BLOCK",
          "value": "CST0001"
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
        "id": "done_avail",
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
        "id": "done_event",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_EVENT_TYPE_01_BLOCK",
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
        "id": "done_move",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_MOVE_REQUEST_01_BLOCK",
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
        "id": "end",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "캐리어가 들어왔다. 다음은 \"캐리어 검증 요청\"."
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
          "nodeId": "req_carr",
          "portId": "out"
        },
        "to": {
          "nodeId": "req_avail",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "req_avail",
          "portId": "out"
        },
        "to": {
          "nodeId": "req_event",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "req_event",
          "portId": "out"
        },
        "to": {
          "nodeId": "req_move",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "req_move",
          "portId": "out"
        },
        "to": {
          "nodeId": "carry",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "carry",
          "portId": "out"
        },
        "to": {
          "nodeId": "done_carr",
          "portId": "in"
        }
      },
      {
        "id": "e6",
        "from": {
          "nodeId": "done_carr",
          "portId": "out"
        },
        "to": {
          "nodeId": "done_avail",
          "portId": "in"
        }
      },
      {
        "id": "e7",
        "from": {
          "nodeId": "done_avail",
          "portId": "out"
        },
        "to": {
          "nodeId": "done_event",
          "portId": "in"
        }
      },
      {
        "id": "e8",
        "from": {
          "nodeId": "done_event",
          "portId": "out"
        },
        "to": {
          "nodeId": "done_move",
          "portId": "in"
        }
      },
      {
        "id": "e9",
        "from": {
          "nodeId": "done_move",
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
      "carry": {
        "position": {
          "x": 1120,
          "y": 40
        },
        "label": "운반(2초)"
      },
      "done_avail": {
        "position": {
          "x": 310,
          "y": 170
        },
        "label": "AVAILABLE = 1"
      },
      "done_carr": {
        "position": {
          "x": 40,
          "y": 170
        },
        "label": "CARR_ID = CST0001"
      },
      "done_event": {
        "position": {
          "x": 580,
          "y": 170
        },
        "label": "EVENT_TYPE = 2(LOAD_COMPLETE)"
      },
      "done_move": {
        "position": {
          "x": 850,
          "y": 170
        },
        "label": "MOVE_REQUEST = 2"
      },
      "end": {
        "position": {
          "x": 1120,
          "y": 170
        },
        "label": "끝"
      },
      "req_avail": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "AVAILABLE = 0"
      },
      "req_carr": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "CARR_ID 비우기"
      },
      "req_event": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "EVENT_TYPE = 1(LOAD_REQUEST)"
      },
      "req_move": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "MOVE_REQUEST = 1"
      }
    },
    "edges": {}
  }
}