{
  "version": "2.0",
  "metadata": {
    "id": "lot-end",
    "name": "수동: 로트 끝 보고(REPORT_LOT_END)",
    "description": "로트의 마지막 패널이 끝난 뒤 실행한다. LOT_NO를 END_LOT_ID에 복사하고 REPORT_LOT_END 값을 하나 늘린다.\n받으면 클라이언트가 호스트에 공정 끝과 작업 완료를 보고한다. 답은 없다. 0으로 내리지 않는다(\"로트 시작 보고\"와 같다).",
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
          "tag": "END_LOT_ID_BLOCK"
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
          "tag": "REPORT_LOT_END_BLOCK",
          "value": "{REPORT_LOT_END_BLOCK+1%}"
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
          "message": "로트 끝을 보고했다: {END_LOT_ID_BLOCK} (신호 {REPORT_LOT_END_BLOCK})."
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
        "label": "로트 ID 복사(LOT_NO → END_LOT_ID)"
      },
      "report": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "끝 신호 = 지금 값 + 1"
      }
    },
    "edges": {}
  }
}