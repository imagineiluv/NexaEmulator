{
  "version": "2.0",
  "metadata": {
    "id": "panel-output",
    "name": "수동: 패널 배출(U_PLACE, 2장)",
    "description": "MAIN의 \"패널 처리\" 뒤 실행한다. UD_CURRENT_CARR_ID_01에 포트의 캐리어 ID를 복사하고, 패널마다 REPORT_U_PLACE_START_01 값을 바꾼다(1, 2).\n클라이언트는 플레이스마다 MAIN의 CIM_READED_PANELID02를 읽는다(NO_READ도 한 장으로 센다). 마지막 패널이 놓이면 작업 완료를 보고한다.\n놓을 때마다 PRODUCT_OUT_REV_COUNT_01을 줄이고, 0이 되면 CARRIER_OUT_REV_FLAG_01도 0으로 내린다(내리지 않으면 다음 예약이 막힌다). 예제는 2장 기준이라 1, 0을 쓴다.",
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
        "id": "carrier",
        "typeId": "plc.copy",
        "joinPolicy": "all",
        "properties": {
          "fromTag": "PORT_CARR_ID_01_BLOCK",
          "tag": "UD_CURRENT_CARR_ID_01_BLOCK"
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
        "id": "pick1",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_U_PICK_START_01_BLOCK",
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
        "id": "place1",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_U_PLACE_START_01_BLOCK",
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
        "id": "left1",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PRODUCT_OUT_REV_COUNT_01_BLOCK",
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
        "id": "gap",
        "typeId": "delay",
        "joinPolicy": "all",
        "properties": {
          "ms": 1000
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
        "id": "pick2",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_U_PICK_START_01_BLOCK",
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
        "id": "place2",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_U_PLACE_START_01_BLOCK",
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
        "id": "left0",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PRODUCT_OUT_REV_COUNT_01_BLOCK",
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
        "id": "flag0",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "CARRIER_OUT_REV_FLAG_01_BLOCK",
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
          "message": "패널 2장을 놓았다. 클라이언트가 작업 완료를 보고한다. 다음은 \"캐리어 배출\"."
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
          "nodeId": "carrier",
          "portId": "out"
        },
        "to": {
          "nodeId": "pick1",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "pick1",
          "portId": "out"
        },
        "to": {
          "nodeId": "place1",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "place1",
          "portId": "out"
        },
        "to": {
          "nodeId": "left1",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "left1",
          "portId": "out"
        },
        "to": {
          "nodeId": "gap",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "gap",
          "portId": "out"
        },
        "to": {
          "nodeId": "pick2",
          "portId": "in"
        }
      },
      {
        "id": "e6",
        "from": {
          "nodeId": "pick2",
          "portId": "out"
        },
        "to": {
          "nodeId": "place2",
          "portId": "in"
        }
      },
      {
        "id": "e7",
        "from": {
          "nodeId": "place2",
          "portId": "out"
        },
        "to": {
          "nodeId": "left0",
          "portId": "in"
        }
      },
      {
        "id": "e8",
        "from": {
          "nodeId": "left0",
          "portId": "out"
        },
        "to": {
          "nodeId": "flag0",
          "portId": "in"
        }
      },
      {
        "id": "e9",
        "from": {
          "nodeId": "flag0",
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
      "carrier": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "배출 캐리어 ID 복사"
      },
      "end": {
        "position": {
          "x": 1120,
          "y": 170
        },
        "label": "끝"
      },
      "flag0": {
        "position": {
          "x": 850,
          "y": 170
        },
        "label": "예약 끝 = 0"
      },
      "gap": {
        "position": {
          "x": 1120,
          "y": 40
        },
        "label": "1초"
      },
      "left0": {
        "position": {
          "x": 580,
          "y": 170
        },
        "label": "남은 예약 = 0"
      },
      "left1": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "남은 예약 = 1"
      },
      "pick1": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "패널 1 픽 = 1"
      },
      "pick2": {
        "position": {
          "x": 40,
          "y": 170
        },
        "label": "패널 2 픽 = 2"
      },
      "place1": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "패널 1 놓기 = 1"
      },
      "place2": {
        "position": {
          "x": 310,
          "y": 170
        },
        "label": "패널 2 놓기 = 2"
      }
    },
    "edges": {}
  }
}