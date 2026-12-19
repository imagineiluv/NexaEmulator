{
  "version": "2.0",
  "metadata": {
    "id": "dv-report",
    "name": "수동: DV 데이터 보고(패널·로트)",
    "description": "공정 값(DV)을 DV_INFO_LIST에 쉼표로 이어 쓰고 보고 신호를 하나 늘린다. 패널마다 REPORT_PANEL_DV_DATA_01, 로트 끝에 REPORT_LOT_DV_DATA.\n두 신호는 값을 가리지 않으므로 0으로 내리지 않는다. EES_MODE가 0이면 클라이언트가 보고하지 않는다.\n값의 순서와 DV ID는 클라이언트 설정(변수 목록)을 따른다. 예제 값은 가짜다.",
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
        "id": "ees",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "ne",
          "tag": "EES_MODE_BLOCK",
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
        "id": "values",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "item": "DV_INFO_LIST",
          "tag": "DV_INFO_LIST_BLOCK",
          "value": "25.3,101.2,0.85"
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
        "id": "panel",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_PANEL_DV_DATA_01_BLOCK",
          "value": "{REPORT_PANEL_DV_DATA_01_BLOCK+1%}"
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
        "id": "gap",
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
        "id": "lot",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_LOT_DV_DATA_BLOCK",
          "value": "{REPORT_LOT_DV_DATA_BLOCK+1%}"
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
        "id": "off",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "EES 모드가 0이라 보고하지 않는다(써도 클라이언트가 무시한다)."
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
          "message": "DV 보고를 마쳤다."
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
          "nodeId": "ees",
          "portId": "true"
        },
        "to": {
          "nodeId": "values",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "values",
          "portId": "out"
        },
        "to": {
          "nodeId": "panel",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "panel",
          "portId": "out"
        },
        "to": {
          "nodeId": "gap",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "gap",
          "portId": "out"
        },
        "to": {
          "nodeId": "lot",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "lot",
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
          "nodeId": "ees",
          "portId": "false"
        },
        "to": {
          "nodeId": "off",
          "portId": "in"
        }
      },
      {
        "id": "e7",
        "from": {
          "nodeId": "off",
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
          "x": 1390,
          "y": 102
        },
        "label": "끝(any)"
      },
      "ees": {
        "position": {
          "x": 40,
          "y": 102
        },
        "label": "EES 모드가 0이 아닌가"
      },
      "gap": {
        "position": {
          "x": 850,
          "y": 102
        },
        "label": "0.5초"
      },
      "lot": {
        "position": {
          "x": 1120,
          "y": 102
        },
        "label": "로트 DV 신호 + 1"
      },
      "off": {
        "position": {
          "x": 310,
          "y": 164
        },
        "label": "EES 모드 0"
      },
      "panel": {
        "position": {
          "x": 580,
          "y": 102
        },
        "label": "패널 DV 신호 + 1"
      },
      "values": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "DV 값 = 25.3,101.2,0.85(항목에 쓴다)"
      }
    },
    "edges": {}
  }
}