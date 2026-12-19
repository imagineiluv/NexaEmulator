{
  "version": "2.0",
  "metadata": {
    "id": "prodthick-check",
    "name": "응답: 제품 두께 확인(REQUEST_PRODTHICK 3 → 1/2)",
    "description": "작업 시작 전에 클라이언트가 PRODTHICK_LOADER, PRODTHICK_UNLOADER를 쓰고 REQUEST_PRODTHICK에 3을 쓴다. 30초 안에 1(OK) 또는 2(NG)로 답한다.\n예제는 두 값이 모두 0보다 크면 OK로 답한다(함께 볼 조건).",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "eq",
          "source": "client",
          "tag": "REQUEST_PRODTHICK_BLOCK",
          "value": "3"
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
        "id": "valid",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "also": "PRODTHICK_UNLOADER_BLOCK > 0",
          "op": "gt",
          "tag": "PRODTHICK_LOADER_BLOCK",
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
        "id": "ok",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REQUEST_PRODTHICK_BLOCK",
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
        "id": "ng",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REQUEST_PRODTHICK_BLOCK",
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
          "nodeId": "valid",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "valid",
          "portId": "true"
        },
        "to": {
          "nodeId": "ok",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "valid",
          "portId": "false"
        },
        "to": {
          "nodeId": "ng",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "ng": {
        "position": {
          "x": 580,
          "y": 164
        },
        "label": "NG = 2"
      },
      "ok": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "OK = 1"
      },
      "read": {
        "position": {
          "x": 40,
          "y": 102
        },
        "label": "두께 읽기(0.3초)"
      },
      "valid": {
        "position": {
          "x": 310,
          "y": 102
        },
        "label": "로더 > 0 그리고 언로더 > 0?"
      }
    },
    "edges": {}
  }
}