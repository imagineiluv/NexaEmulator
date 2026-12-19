{
  "version": "2.0",
  "metadata": {
    "id": "lot-start",
    "name": "수동: 로트 시작 보고(REPORT_LOT_START)",
    "description": "작업 시작(START) 뒤 첫 패널을 넣기 전에 실행한다. LOT_NO를 START_LOT_ID에 복사하고 REPORT_LOT_START 값을 하나 늘린다.\n받으면 클라이언트가 호스트에 작업 시작과 공정 시작을 보고한다. 답은 없다.\n클라이언트는 이 신호의 값을 가리지 않으므로 0으로 내리지 않는다(0을 쓰면 한 번 더 보고된다). 값을 늘리기만 한다.",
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
        "id": "lot_id",
        "typeId": "plc.copy",
        "joinPolicy": "all",
        "properties": {
          "fromTag": "LOT_NO_BLOCK",
          "tag": "START_LOT_ID_BLOCK"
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
        "id": "report",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "REPORT_LOT_START_BLOCK",
          "value": "{REPORT_LOT_START_BLOCK+1%}"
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
          "message": "로트 시작을 보고했다: {START_LOT_ID_BLOCK} (신호 {REPORT_LOT_START_BLOCK})."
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
          "nodeId": "lot_id",
          "portId": "out"
        },
        "to": {
          "nodeId": "report",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "report",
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
      "end": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "끝"
      },
      "lot_id": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "로트 ID 복사(LOT_NO → START_LOT_ID)"
      },
      "report": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "시작 신호 = 지금 값 + 1"
      }
    },
    "edges": {}
  }
}