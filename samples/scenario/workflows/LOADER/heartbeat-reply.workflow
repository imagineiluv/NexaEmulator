{
  "version": "2.0",
  "metadata": {
    "id": "heartbeat",
    "name": "응답: 연결 확인(NETWORK_STATE 1 → 0)",
    "description": "클라이언트 PLC 드라이버가 연결 확인으로 NETWORK_STATE에 1을 쓰면 1초 뒤 0으로 내린다. 드라이버마다(로더·메인·언로더) 따로 쓴다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "eq",
          "source": "client",
          "tag": "NETWORK_STATE_BLOCK",
          "value": "1"
        }
      }
    }
  },
  "graph": {
    "nodes": [
      {
        "id": "hold",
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
        "id": "reset",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "NETWORK_STATE_BLOCK",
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
          "nodeId": "hold",
          "portId": "out"
        },
        "to": {
          "nodeId": "reset",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "hold": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "1초"
      },
      "reset": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "0으로 내리기"
      }
    },
    "edges": {}
  }
}