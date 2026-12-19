{
  "version": "2.0",
  "metadata": {
    "id": "input-ready",
    "name": "응답: 투입 준비(EQUIPMENT_INPUT_READY_COMPLETE 3 → 1)",
    "description": "로트 검증이 OK면 클라이언트가 3을 쓴다. 설비가 투입 준비를 마쳤다는 뜻으로 1을 쓴다.\n그러면 클라이언트가 호스트 명령(HOST_CMD_TYPE 1 START)을 보낸다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "eq",
          "source": "client",
          "tag": "EQUIPMENT_INPUT_READY_COMPLETE_BLOCK",
          "value": "3"
        }
      }
    }
  },
  "graph": {
    "nodes": [
      {
        "id": "prepare",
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
        "id": "ready",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EQUIPMENT_INPUT_READY_COMPLETE_BLOCK",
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
      }
    ],
    "edges": [
      {
        "id": "e1",
        "from": {
          "nodeId": "prepare",
          "portId": "out"
        },
        "to": {
          "nodeId": "ready",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "prepare": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "준비(0.5초)"
      },
      "ready": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "투입 준비 완료 = 1"
      }
    },
    "edges": {}
  }
}