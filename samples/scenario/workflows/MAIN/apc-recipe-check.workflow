{
  "version": "2.0",
  "metadata": {
    "id": "apc-recipe-check",
    "name": "응답: APC 레시피 받기(CHECK_RECIPE_WRITE_APC 1 → 0)",
    "description": "호스트가 APC 레시피를 내려 주면 클라이언트가 APC_INFO_LIST와 RECIPE_ID를 쓰고 CHECK_RECIPE_WRITE_APC에 1을 쓴다(APC 버튼이 켜져 있을 때만).\n받았다는 뜻으로 0을 쓴다(클라이언트는 0만 받는다). 이어서 클라이언트가 RESULT_LOT_VALIDATION_APC에 3을 쓰면 \"APC 로트 검증\"이 답한다. 모두 30초 안에 끝나야 한다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "eq",
          "source": "client",
          "tag": "CHECK_RECIPE_WRITE_APC_BLOCK",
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
        "id": "recipe",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "APC 레시피 {RECIPE_ID_BLOCK}: {APC_INFO_LIST_BLOCK}"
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
          "tag": "CHECK_RECIPE_WRITE_APC_BLOCK",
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
          "nodeId": "recipe",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "recipe",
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
      "read": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "레시피 읽기(0.5초)"
      },
      "recipe": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "받은 레시피"
      }
    },
    "edges": {}
  }
}