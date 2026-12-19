{
  "version": "2.0",
  "metadata": {
    "id": "panel-output",
    "name": "수동: 패널 배출(U_PLACE, 2장)",
    "description": "MAIN의 \"패널 처리\" 뒤 실행한다. UD_CURRENT_CARR_ID_01에 포트의 캐리어 ID를 복사하고, 패널마다 REPORT_U_PLACE_START_01 값을 바꾼다(1, 2).\n클라이언트는 플레이스마다 MAIN의 CIM_READED_PANELID02를 읽는다(NO_READ도 한 장으로 센다). 마지막 패널이 놓이면 작업 완료를 보고한다.\n클라이언트가 배출을 예약하면 PRODUCT_OUT_REV_COUNT_01에 장수를 쓰고 CARRIER_OUT_REV_FLAG_01에 1을 쓴다. 놓을 때마다 장수를 하나씩 줄이고(예약이 없으면 그대로),\n0이 되면 CARRIER_OUT_REV_FLAG_01도 0으로 내린다(내리지 않으면 다음 예약이 막힌다). 예제는 패널 2장 기준이다.",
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
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "gt",
          "tag": "PRODUCT_OUT_REV_COUNT_01_BLOCK",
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
        "id": "count1",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PRODUCT_OUT_REV_COUNT_01_BLOCK",
          "value": "{PRODUCT_OUT_REV_COUNT_01_BLOCK-1}"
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
        "joinPolicy": "any",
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
        "id": "left2",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "gt",
          "tag": "PRODUCT_OUT_REV_COUNT_01_BLOCK",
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
        "id": "count2",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PRODUCT_OUT_REV_COUNT_01_BLOCK",
          "value": "{PRODUCT_OUT_REV_COUNT_01_BLOCK-1}"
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
        "id": "all_out",
        "typeId": "plc.check",
        "joinPolicy": "any",
        "properties": {
          "op": "eq",
          "tag": "PRODUCT_OUT_REV_COUNT_01_BLOCK",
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
        "id": "still",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "예약이 아직 {PRODUCT_OUT_REV_COUNT_01_BLOCK}장 남았다. 예약 플래그를 그대로 둔다."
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
        "joinPolicy": "any",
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
          "portId": "true"
        },
        "to": {
          "nodeId": "count1",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "count1",
          "portId": "out"
        },
        "to": {
          "nodeId": "gap",
          "portId": "in"
        }
      },
      {
        "id": "e6",
        "from": {
          "nodeId": "left1",
          "portId": "false"
        },
        "to": {
          "nodeId": "gap",
          "portId": "in"
        }
      },
      {
        "id": "e7",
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
        "id": "e8",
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
        "id": "e9",
        "from": {
          "nodeId": "place2",
          "portId": "out"
        },
        "to": {
          "nodeId": "left2",
          "portId": "in"
        }
      },
      {
        "id": "e10",
        "from": {
          "nodeId": "left2",
          "portId": "true"
        },
        "to": {
          "nodeId": "count2",
          "portId": "in"
        }
      },
      {
        "id": "e11",
        "from": {
          "nodeId": "count2",
          "portId": "out"
        },
        "to": {
          "nodeId": "all_out",
          "portId": "in"
        }
      },
      {
        "id": "e12",
        "from": {
          "nodeId": "left2",
          "portId": "false"
        },
        "to": {
          "nodeId": "all_out",
          "portId": "in"
        }
      },
      {
        "id": "e13",
        "from": {
          "nodeId": "all_out",
          "portId": "true"
        },
        "to": {
          "nodeId": "flag0",
          "portId": "in"
        }
      },
      {
        "id": "e14",
        "from": {
          "nodeId": "flag0",
          "portId": "out"
        },
        "to": {
          "nodeId": "end",
          "portId": "in"
        }
      },
      {
        "id": "e15",
        "from": {
          "nodeId": "all_out",
          "portId": "false"
        },
        "to": {
          "nodeId": "still",
          "portId": "in"
        }
      },
      {
        "id": "e16",
        "from": {
          "nodeId": "still",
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
      "all_out": {
        "position": {
          "x": 2740,
          "y": 102
        },
        "label": "예약을 다 채웠나(= 0, any)"
      },
      "carrier": {
        "position": {
          "x": 40,
          "y": 102
        },
        "label": "배출 캐리어 ID 복사"
      },
      "count1": {
        "position": {
          "x": 1120,
          "y": 102
        },
        "label": "남은 예약 - 1"
      },
      "count2": {
        "position": {
          "x": 2470,
          "y": 102
        },
        "label": "남은 예약 - 1"
      },
      "end": {
        "position": {
          "x": 3280,
          "y": 102
        },
        "label": "끝(any)"
      },
      "flag0": {
        "position": {
          "x": 3010,
          "y": 40
        },
        "label": "예약 끝 = 0"
      },
      "gap": {
        "position": {
          "x": 1390,
          "y": 102
        },
        "label": "1초(any)"
      },
      "left1": {
        "position": {
          "x": 850,
          "y": 102
        },
        "label": "예약이 남았나(> 0)"
      },
      "left2": {
        "position": {
          "x": 2200,
          "y": 102
        },
        "label": "예약이 남았나(> 0)"
      },
      "pick1": {
        "position": {
          "x": 310,
          "y": 102
        },
        "label": "패널 1 픽 = 1"
      },
      "pick2": {
        "position": {
          "x": 1660,
          "y": 102
        },
        "label": "패널 2 픽 = 2"
      },
      "place1": {
        "position": {
          "x": 580,
          "y": 102
        },
        "label": "패널 1 놓기 = 1"
      },
      "place2": {
        "position": {
          "x": 1930,
          "y": 102
        },
        "label": "패널 2 놓기 = 2"
      },
      "still": {
        "position": {
          "x": 3010,
          "y": 164
        },
        "label": "예약이 남음"
      }
    },
    "edges": {}
  }
}