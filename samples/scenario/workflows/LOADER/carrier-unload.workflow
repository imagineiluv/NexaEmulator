{
  "version": "2.0",
  "metadata": {
    "id": "carrier-unload",
    "name": "수동: 캐리어 배출(UNLOAD_REQUEST → UNLOAD_COMPLETE)",
    "description": "포트 01의 캐리어를 내보낸다(패널을 다 꺼낸 빈 캐리어, 또는 검증 NG 캐리어).\nPORT_CARR_ID는 남겨 둔다. 클라이언트가 UNLOAD_COMPLETE 때 이 ID로 캐리어를 지운다.",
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
        "id": "req_avail",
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
        "id": "req_event",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_EVENT_TYPE_01_BLOCK",
          "value": "3"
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
          "value": "3"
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
        "id": "done_avail",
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
        "id": "done_event",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_EVENT_TYPE_01_BLOCK",
          "value": "4"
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
          "value": "4"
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
          "message": "캐리어가 나갔다."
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
          "nodeId": "req_avail",
          "portId": "out"
        },
        "to": {
          "nodeId": "req_event",
          "portId": "in"
        }
      },
      {
        "id": "e2",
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
        "id": "e3",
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
        "id": "e4",
        "from": {
          "nodeId": "carry",
          "portId": "out"
        },
        "to": {
          "nodeId": "done_avail",
          "portId": "in"
        }
      },
      {
        "id": "e5",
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
        "id": "e6",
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
        "id": "e7",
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
          "x": 850,
          "y": 40
        },
        "label": "반출(2초)"
      },
      "done_avail": {
        "position": {
          "x": 40,
          "y": 170
        },
        "label": "AVAILABLE = 0"
      },
      "done_event": {
        "position": {
          "x": 310,
          "y": 170
        },
        "label": "EVENT_TYPE = 4(UNLOAD_COMPLETE)"
      },
      "done_move": {
        "position": {
          "x": 580,
          "y": 170
        },
        "label": "MOVE_REQUEST = 4"
      },
      "end": {
        "position": {
          "x": 850,
          "y": 170
        },
        "label": "끝"
      },
      "req_avail": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "AVAILABLE = 1"
      },
      "req_event": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "EVENT_TYPE = 3(UNLOAD_REQUEST)"
      },
      "req_move": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "MOVE_REQUEST = 3"
      }
    },
    "edges": {}
  }
}