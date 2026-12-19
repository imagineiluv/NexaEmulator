{
  "version": "2.0",
  "metadata": {
    "id": "startup",
    "name": "시작: 메인 초기값",
    "description": "장치가 시작할 때 한 번 돈다. 원격 모드와 대기 상태를 둔다.\nCIM_READED_PANELID02를 NO_READ로 둔다. 클라이언트는 언로더 플레이스마다 이 값을 읽고 다시 NO_READ로 쓴다. 비어 있으면 패널로 세지 않는다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "on": "startup"
        }
      }
    }
  },
  "graph": {
    "nodes": [
      {
        "id": "ees",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EES_MODE_BLOCK",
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
        "id": "state",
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
        "id": "barcode",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "CIM_READED_PANELID02_BLOCK",
          "value": "NO_READ"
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
          "message": "초기값을 썼다."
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
          "portId": "out"
        },
        "to": {
          "nodeId": "state",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "state",
          "portId": "out"
        },
        "to": {
          "nodeId": "barcode",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "barcode",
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
      "barcode": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "언로더 바코드 결과 = NO_READ"
      },
      "ees": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "EES 모드 = 2(원격)"
      },
      "end": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "끝"
      },
      "state": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "설비 상태 = 3(대기)"
      }
    },
    "edges": {}
  }
}