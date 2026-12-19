{
  "version": "2.0",
  "metadata": {
    "id": "carrier-complete",
    "name": "수동: 배출 캐리어 완료(UD_CARR_COMP_EVENT_01)",
    "description": "\"패널 배출\" 뒤 배출 캐리어가 끝났다고 알린다. UD_CURRENT_CARR_ID_01의 캐리어로 클라이언트가 작업 완료를 보고하고 작업을 지운 뒤 현재 캐리어를 비운다.\n값이 바뀔 때마다(0은 무시) 처리하고 답은 없다. 클라이언트는 마지막 플레이스에서도 작업 완료를 보고하므로, 어느 쪽을 쓰는지는 설비에 따라 다르다(README).",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "on": "manual",
          "whileRunning": "queue"
        }
      }
    }
  },
  "graph": {
    "nodes": [
      {
        "id": "complete",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "UD_CARR_COMP_EVENT_01_BLOCK",
          "value": "{UD_CARR_COMP_EVENT_01_BLOCK+1%}"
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
          "message": "배출 캐리어 {UD_CURRENT_CARR_ID_01_BLOCK} 완료를 알렸다."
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
          "nodeId": "complete",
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
      "complete": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "완료 신호 + 1"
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