{
  "version": "2.0",
  "metadata": {
    "id": "startup",
    "name": "시작: 언로더 초기값",
    "description": "장치가 시작할 때 한 번 돈다. 클라이언트가 처음 읽을 값(원격 모드, 대기 상태, 포트 01 정보)을 둔다.",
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
        "id": "port_id",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_ID_01_BLOCK",
          "value": "UP01"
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
        "id": "access",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "PORT_ACCESS_MODE_01_BLOCK",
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
        "id": "avail",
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
          "nodeId": "port_id",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "port_id",
          "portId": "out"
        },
        "to": {
          "nodeId": "access",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "access",
          "portId": "out"
        },
        "to": {
          "nodeId": "avail",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "avail",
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
      "access": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "접근 모드 = 1(자동)"
      },
      "avail": {
        "position": {
          "x": 40,
          "y": 170
        },
        "label": "포트 상태 = 0(비어 있음)"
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
          "x": 310,
          "y": 170
        },
        "label": "끝"
      },
      "port_id": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "포트 ID = UP01"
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