{
  "version": "2.0",
  "metadata": {
    "id": "terminal-ack",
    "name": "응답: 터미널 메시지 확인(TERMINAL_EVENT → 0)",
    "description": "호스트 터미널 메시지가 오면 클라이언트가 TERMINAL_WORD에 글을, TERMINAL_EVENT에 0이 아닌 값을 쓴다.\n작업자가 3초 뒤 확인한 것으로 보고 0을 쓴다. 클라이언트는 메시지 창을 닫는다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "ne",
          "source": "client",
          "tag": "TERMINAL_EVENT_BLOCK",
          "value": "0"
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
          "ms": 3000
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
        "id": "ack",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "TERMINAL_EVENT_BLOCK",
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
          "nodeId": "ack",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "ack": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "확인 = 0"
      },
      "read": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "작업자 확인(3초)"
      }
    },
    "edges": {}
  }
}