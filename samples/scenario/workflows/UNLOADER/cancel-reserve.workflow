{
  "version": "2.0",
  "metadata": {
    "id": "cancel-reserve",
    "name": "응답: 예약 캐리어 취소(CANCEL_RESERVE_CARRIER_REQUEST 1 → 0)",
    "description": "호스트가 예약한 캐리어를 취소하면 클라이언트가 CANCEL_RESERVE_REQUEST_CARRIER_ID를 쓰고 0.3초 뒤 CANCEL_RESERVE_CARRIER_REQUEST에 1을 쓴다.\n30초 안에 0으로 답하면 클라이언트가 호스트에 받았다고 답한다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "eq",
          "source": "client",
          "tag": "CANCEL_RESERVE_CARRIER_REQUEST_BLOCK",
          "value": "1"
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
        "id": "message",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "예약 취소: {CANCEL_RESERVE_REQUEST_CARRIER_ID_BLOCK}"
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
          "tag": "CANCEL_RESERVE_CARRIER_REQUEST_BLOCK",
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
        "label": "받음 = 0"
      },
      "message": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "취소할 캐리어"
      },
      "read": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "취소 읽기(0.5초)"
      }
    },
    "edges": {}
  }
}