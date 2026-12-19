{
  "version": "2.0",
  "metadata": {
    "id": "panel-process",
    "name": "수동: 패널 처리(PANEL START/END, 2장)",
    "description": "로더의 \"패널 투입\" 뒤 실행한다. 클라이언트가 작업 시작 때 쓴 PANEL_ID01, PANEL_ID02를 START_PANEL_ID_01, END_PANEL_ID_01에 복사하고\nREPORT_PANEL_START_01, REPORT_PANEL_END_01 값을 바꾼다(1, 2). 다음은 UNLOADER의 \"패널 배출\".",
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
        "id": "start1_id",
        "typeId": "plc.copy",
        "joinPolicy": "all",
        "properties": {
          "fromTag": "PANEL_ID01_BLOCK",
          "tag": "START_PANEL_ID_01_BLOCK"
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
        "id": "start1",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_PANEL_START_01_BLOCK",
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
        "id": "work1",
        "typeId": "delay",
        "joinPolicy": "all",
        "properties": {
          "ms": 1500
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
        "id": "end1_id",
        "typeId": "plc.copy",
        "joinPolicy": "all",
        "properties": {
          "fromTag": "PANEL_ID01_BLOCK",
          "tag": "END_PANEL_ID_01_BLOCK"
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
        "id": "end1",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_PANEL_END_01_BLOCK",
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
        "id": "start2_id",
        "typeId": "plc.copy",
        "joinPolicy": "all",
        "properties": {
          "fromTag": "PANEL_ID02_BLOCK",
          "tag": "START_PANEL_ID_01_BLOCK"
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
        "id": "start2",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_PANEL_START_01_BLOCK",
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
        "id": "work2",
        "typeId": "delay",
        "joinPolicy": "all",
        "properties": {
          "ms": 1500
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
        "id": "end2_id",
        "typeId": "plc.copy",
        "joinPolicy": "all",
        "properties": {
          "fromTag": "PANEL_ID02_BLOCK",
          "tag": "END_PANEL_ID_01_BLOCK"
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
        "id": "end2",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_PANEL_END_01_BLOCK",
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
          "message": "패널 2장을 처리했다. 다음은 UNLOADER의 \"패널 배출\"."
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
          "nodeId": "start1_id",
          "portId": "out"
        },
        "to": {
          "nodeId": "start1",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "start1",
          "portId": "out"
        },
        "to": {
          "nodeId": "work1",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "work1",
          "portId": "out"
        },
        "to": {
          "nodeId": "end1_id",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "end1_id",
          "portId": "out"
        },
        "to": {
          "nodeId": "end1",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "end1",
          "portId": "out"
        },
        "to": {
          "nodeId": "start2_id",
          "portId": "in"
        }
      },
      {
        "id": "e6",
        "from": {
          "nodeId": "start2_id",
          "portId": "out"
        },
        "to": {
          "nodeId": "start2",
          "portId": "in"
        }
      },
      {
        "id": "e7",
        "from": {
          "nodeId": "start2",
          "portId": "out"
        },
        "to": {
          "nodeId": "work2",
          "portId": "in"
        }
      },
      {
        "id": "e8",
        "from": {
          "nodeId": "work2",
          "portId": "out"
        },
        "to": {
          "nodeId": "end2_id",
          "portId": "in"
        }
      },
      {
        "id": "e9",
        "from": {
          "nodeId": "end2_id",
          "portId": "out"
        },
        "to": {
          "nodeId": "end2",
          "portId": "in"
        }
      },
      {
        "id": "e10",
        "from": {
          "nodeId": "end2",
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
          "x": 40,
          "y": 300
        },
        "label": "끝"
      },
      "end1": {
        "position": {
          "x": 1120,
          "y": 40
        },
        "label": "패널 1 끝 = 1"
      },
      "end1_id": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "패널 1 ID → END_PANEL_ID"
      },
      "end2": {
        "position": {
          "x": 1120,
          "y": 170
        },
        "label": "패널 2 끝 = 2"
      },
      "end2_id": {
        "position": {
          "x": 850,
          "y": 170
        },
        "label": "패널 2 ID → END_PANEL_ID"
      },
      "start1": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "패널 1 시작 = 1"
      },
      "start1_id": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "패널 1 ID → START_PANEL_ID"
      },
      "start2": {
        "position": {
          "x": 310,
          "y": 170
        },
        "label": "패널 2 시작 = 2"
      },
      "start2_id": {
        "position": {
          "x": 40,
          "y": 170
        },
        "label": "패널 2 ID → START_PANEL_ID"
      },
      "work1": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "처리(1.5초)"
      },
      "work2": {
        "position": {
          "x": 580,
          "y": 170
        },
        "label": "처리(1.5초)"
      }
    },
    "edges": {}
  }
}