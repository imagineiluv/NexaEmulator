{
  "version": "2.0",
  "metadata": {
    "id": "recipe-check",
    "name": "응답: 레시피 확인(CHECK_RECIPE_WRITE 1 → 0)",
    "description": "작업 시작 때 클라이언트가 RECIPE_ID와 로트 정보(LOT_NO, MODEL, USER_ID, PANEL_ID01~)를 쓰고 CHECK_RECIPE_WRITE에 1을 쓴다.\n레시피를 받았다는 뜻으로 0을 쓴다(1이 아닌 값이면 된다). 30초 안에 답이 없으면 클라이언트가 작업 시작을 거절한다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "eq",
          "source": "client",
          "tag": "CHECK_RECIPE_WRITE_BLOCK",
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
        "id": "ack",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "CHECK_RECIPE_WRITE_BLOCK",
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
        "label": "받음 = 0"
      },
      "read": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "레시피 읽기(0.5초)"
      }
    },
    "edges": {}
  }
}