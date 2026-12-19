{
  "version": "2.0",
  "metadata": {
    "id": "zone-process",
    "name": "수동: 존 시작·끝 보고(ZONE 01)",
    "description": "패널이 설비 안의 존(구역) 01에 들어오고 나가는 것을 보고한다. 존 번호는 01~30이고 블록 이름에 밑줄이 없다.\n클라이언트는 원격 모드에서 그 존의 하위 설비에 대해 호스트에 제품 시작·완료를 보고하고, 로컬 모드에서는 기록만 남긴다(오프라인이면 무시).\n신호는 0을 무시하므로 값을 늘린다. ZONE_PANEL_EXIST01은 기록만 남는다. 예제는 PANEL_ID01 한 장을 존 01에 2초 둔다.",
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
        "id": "start_id",
        "typeId": "plc.copy",
        "joinPolicy": "all",
        "properties": {
          "fromTag": "PANEL_ID01_BLOCK",
          "tag": "ZONE_START_PANEL_ID01_BLOCK"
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
        "id": "start",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_ZONE_START01_BLOCK",
          "value": "{REPORT_ZONE_START01_BLOCK+1%}"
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
        "id": "exist_on",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "ZONE_PANEL_EXIST01_BLOCK",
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
        "id": "stay",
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
        "id": "end_id",
        "typeId": "plc.copy",
        "joinPolicy": "all",
        "properties": {
          "fromTag": "PANEL_ID01_BLOCK",
          "tag": "ZONE_END_PANEL_ID01_BLOCK"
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
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_ZONE_END01_BLOCK",
          "value": "{REPORT_ZONE_END01_BLOCK+1%}"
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
        "id": "exist_off",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "ZONE_PANEL_EXIST01_BLOCK",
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
        "joinPolicy": "all",
        "properties": {
          "message": "존 01을 지났다: {ZONE_END_PANEL_ID01_BLOCK}."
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
          "nodeId": "start_id",
          "portId": "out"
        },
        "to": {
          "nodeId": "start",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "start",
          "portId": "out"
        },
        "to": {
          "nodeId": "exist_on",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "exist_on",
          "portId": "out"
        },
        "to": {
          "nodeId": "stay",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "stay",
          "portId": "out"
        },
        "to": {
          "nodeId": "end_id",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "end_id",
          "portId": "out"
        },
        "to": {
          "nodeId": "end",
          "portId": "in"
        }
      },
      {
        "id": "e6",
        "from": {
          "nodeId": "end",
          "portId": "out"
        },
        "to": {
          "nodeId": "exist_off",
          "portId": "in"
        }
      },
      {
        "id": "e7",
        "from": {
          "nodeId": "exist_off",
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
          "x": 1930,
          "y": 40
        },
        "label": "끝"
      },
      "end": {
        "position": {
          "x": 1390,
          "y": 40
        },
        "label": "존 끝 신호 + 1"
      },
      "end_id": {
        "position": {
          "x": 1120,
          "y": 40
        },
        "label": "나간 패널 ID(PANEL_ID01 → ZONE_END_PANEL_ID01)"
      },
      "exist_off": {
        "position": {
          "x": 1660,
          "y": 40
        },
        "label": "패널 없음 = 0"
      },
      "exist_on": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "패널 있음 = 1"
      },
      "start": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "존 시작 신호 + 1"
      },
      "start_id": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "들어온 패널 ID(PANEL_ID01 → ZONE_START_PANEL_ID01)"
      },
      "stay": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "존에 머무르기(2초)"
      }
    },
    "edges": {}
  }
}