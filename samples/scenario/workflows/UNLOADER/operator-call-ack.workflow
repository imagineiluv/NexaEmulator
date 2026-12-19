{
  "version": "2.0",
  "metadata": {
    "id": "operator-call-ack",
    "name": "응답: 작업자 호출 확인(OPERATOR_CALL_EVENT → 0)",
    "description": "호스트가 작업자 호출(OPCALL)을 보내면 클라이언트가 OPERATOR_CALL_WORD에 글(38자까지)을 쓰고 0.3초 뒤 OPERATOR_CALL_EVENT 값을 하나 늘린다.\n작업자가 2초 뒤 확인한 것으로 보고 0을 쓴다. 클라이언트는 0을 받으면 다른 장치의 호출도 지운다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "ne",
          "source": "client",
          "tag": "OPERATOR_CALL_EVENT_BLOCK",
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
        "id": "message",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "작업자 호출: {OPERATOR_CALL_WORD_BLOCK}"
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
          "tag": "OPERATOR_CALL_EVENT_BLOCK",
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
          "nodeId": "message",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "message",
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
          "x": 580,
          "y": 40
        },
        "label": "확인 = 0"
      },
      "message": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "호출 글"
      },
      "read": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "작업자 확인(2초)"
      }
    },
    "edges": {}
  }
}