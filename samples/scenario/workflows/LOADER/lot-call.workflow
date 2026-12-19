{
  "version": "2.0",
  "metadata": {
    "id": "lot-call",
    "name": "수동: 로트 호출(REQUEST_LOT_CALL_SIGNAL)",
    "description": "설비가 다음 로트를 불러 달라고 알린다. 값이 바뀔 때마다(0은 무시) 클라이언트가 호스트에 투입 요청을 보고한다. 답은 없다.",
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
        "id": "call",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REQUEST_LOT_CALL_SIGNAL_BLOCK",
          "value": "{REQUEST_LOT_CALL_SIGNAL_BLOCK+1%}"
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
          "message": "로트를 불렀다(신호 {REQUEST_LOT_CALL_SIGNAL_BLOCK})."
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
          "nodeId": "call",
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
      "call": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "호출 신호 + 1"
      },
      "end": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "끝"
      }
    },
    "edges": {}
  }
}