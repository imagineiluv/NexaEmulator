{
  "version": "2.0",
  "metadata": {
    "id": "host-command",
    "name": "응답: 호스트 명령(HOST_CMD_REQUEST 1 → 0)",
    "description": "클라이언트가 HOST_CMD_TYPE(1 START, 3 CANCEL, 5 PAUSE, 6 RESUME)과 명령 데이터(캐리어, 로트, 레시피, 패널 ID)를 쓰고 HOST_CMD_REQUEST에 1을 쓰면 돈다.\n명령에 맞게 설비 상태를 바꾸고 HOST_CMD_REQUEST를 0으로 내려 받았다고 알린다.\n클라이언트는 0을 받을 때 HOST_CMD_TYPE과 HOST_CMD_LOT_ID를 다시 읽으므로 둘은 건드리지 않는다.",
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
        "id": "is_start",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "HOST_CMD_TYPE_BLOCK",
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
        "id": "is_cancel",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "HOST_CMD_TYPE_BLOCK",
          "value": "3"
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
        "id": "is_pause",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "HOST_CMD_TYPE_BLOCK",
          "value": "5"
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
        "id": "is_resume",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "HOST_CMD_TYPE_BLOCK",
          "value": "6"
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
        "id": "run",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EQUIPMENT_STATE_BLOCK",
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
        "id": "idle",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EQUIPMENT_STATE_BLOCK",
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
        "id": "paused",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "PAUSE: 진행 중인 패널까지 마치고 멈춘다."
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
        "id": "resumed",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "RESUME: 다시 진행한다."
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
          "message": "다른 명령이다. 받았다고만 알린다."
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
      },
      {
        "id": "end",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "호스트 명령을 받았다고 알렸다."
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
          "nodeId": "is_start",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "is_start",
          "portId": "true"
        },
        "to": {
          "nodeId": "run",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "is_start",
          "portId": "false"
        },
        "to": {
          "nodeId": "is_cancel",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "is_cancel",
          "portId": "true"
        },
        "to": {
          "nodeId": "idle",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "is_cancel",
          "portId": "false"
        },
        "to": {
          "nodeId": "is_pause",
          "portId": "in"
        }
      },
      {
        "id": "e6",
        "from": {
          "nodeId": "is_pause",
          "portId": "true"
        },
        "to": {
          "nodeId": "paused",
          "portId": "in"
        }
      },
      {
        "id": "e7",
        "from": {
          "nodeId": "is_pause",
          "portId": "false"
        },
        "to": {
          "nodeId": "is_resume",
          "portId": "in"
        }
      },
      {
        "id": "e8",
        "from": {
          "nodeId": "is_resume",
          "portId": "true"
        },
        "to": {
          "nodeId": "resumed",
          "portId": "in"
        }
      },
      {
        "id": "e9",
        "from": {
          "nodeId": "is_resume",
          "portId": "false"
        },
        "to": {
          "nodeId": "other",
          "portId": "in"
        }
      },
      {
        "id": "e10",
        "from": {
          "nodeId": "run",
          "portId": "out"
        },
        "to": {
          "nodeId": "reply",
          "portId": "in"
        }
      },
      {
        "id": "e11",
        "from": {
          "nodeId": "idle",
          "portId": "out"
        },
        "to": {
          "nodeId": "reply",
          "portId": "in"
        }
      },
      {
        "id": "e12",
        "from": {
          "nodeId": "paused",
          "portId": "out"
        },
        "to": {
          "nodeId": "reply",
          "portId": "in"
        }
      },
      {
        "id": "e13",
        "from": {
          "nodeId": "resumed",
          "portId": "out"
        },
        "to": {
          "nodeId": "reply",
          "portId": "in"
        }
      },
      {
        "id": "e14",
        "from": {
          "nodeId": "other",
          "portId": "out"
        },
        "to": {
          "nodeId": "reply",
          "portId": "in"
        }
      },
      {
        "id": "e15",
        "from": {
          "nodeId": "reply",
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
      "end": {
        "position": {
          "x": 1930,
          "y": 105
        },
        "label": "끝"
      },
      "idle": {
        "position": {
          "x": 580,
          "y": 170
        },
        "label": "CANCEL: 설비 상태 = 3(대기)"
      },
      "is_cancel": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "CANCEL(3)?"
      },
      "is_pause": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "PAUSE(5)?"
      },
      "is_resume": {
        "position": {
          "x": 1120,
          "y": 40
        },
        "label": "RESUME(6)?"
      },
      "is_start": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "START(1)?"
      },
      "other": {
        "position": {
          "x": 1390,
          "y": 40
        },
        "label": "다른 명령"
      },
      "paused": {
        "position": {
          "x": 850,
          "y": 170
        },
        "label": "PAUSE"
      },
      "read": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "명령 읽기(0.3초)"
      },
      "reply": {
        "position": {
          "x": 1660,
          "y": 105
        },
        "label": "받음 = 0(any)"
      },
      "resumed": {
        "position": {
          "x": 1120,
          "y": 170
        },
        "label": "RESUME"
      },
      "run": {
        "position": {
          "x": 310,
          "y": 170
        },
        "label": "START: 설비 상태 = 1(가동)"
      }
    },
    "edges": {}
  }
}