{
  "version": "2.0",
  "metadata": {
    "id": "apc-button",
    "name": "수동: APC 버튼 켜기 ↔ 끄기(APC_BUTTON_STATE)",
    "description": "APC 레시피를 받으려면 APC 버튼이 켜져 있어야 한다(1). 꺼져 있으면 클라이언트가 호스트의 APC 레시피를 바로 거절한다.\n누를 때마다 켜고 끈다. 장치를 띄우면 꺼져 있다(0).",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "on": "manual"
        }
      }
    }
  },
  "graph": {
    "nodes": [
      {
        "id": "is_on",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "APC_BUTTON_STATE_BLOCK",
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
        "id": "off",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "APC_BUTTON_STATE_BLOCK",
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
        "id": "on",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "APC_BUTTON_STATE_BLOCK",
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
        "id": "done",
        "typeId": "log",
        "joinPolicy": "any",
        "properties": {
          "message": "APC 버튼 = {APC_BUTTON_STATE_BLOCK}."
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
          "nodeId": "is_on",
          "portId": "true"
        },
        "to": {
          "nodeId": "off",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "off",
          "portId": "out"
        },
        "to": {
          "nodeId": "done",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "is_on",
          "portId": "false"
        },
        "to": {
          "nodeId": "on",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "on",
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
          "x": 580,
          "y": 102
        },
        "label": "끝(any)"
      },
      "is_on": {
        "position": {
          "x": 40,
          "y": 102
        },
        "label": "지금 켜짐(1)인가"
      },
      "off": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "참: 끄기 = 0"
      },
      "on": {
        "position": {
          "x": 310,
          "y": 164
        },
        "label": "거짓: 켜기 = 1"
      }
    },
    "edges": {}
  }
}