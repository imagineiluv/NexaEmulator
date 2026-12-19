{
  "version": "2.0",
  "metadata": {
    "id": "rfid-result",
    "name": "응답: 캐리어 검증 결과(RFID_IP)",
    "description": "클라이언트가 RFID_IP_01에 검증 결과를 쓰면 돈다(1 OK, 2 NG).\nOK면 호스트가 작업 시작(START)을 보내고, NG면 \"캐리어 배출\"로 내보낸다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": {
          "item": "",
          "on": "write",
          "op": "ne",
          "source": "client",
          "tag": "RFID_IP_01_BLOCK",
          "value": "0"
        }
      }
    }
  },
  "graph": {
    "nodes": [
      {
        "id": "ok",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "RFID_IP_01_BLOCK",
          "value": "1"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "true",
            "direction": "output"
          },
          {
            "id": "false",
            "direction": "output"
          }
        ]
      },
      {
        "id": "passed",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "캐리어 검증 OK. 호스트가 작업 시작(START)을 보낸다."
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
        "id": "failed",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "캐리어 검증 NG. \"캐리어 배출\"로 내보낸다."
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
          "nodeId": "ok",
          "portId": "true"
        },
        "to": {
          "nodeId": "passed",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "ok",
          "portId": "false"
        },
        "to": {
          "nodeId": "failed",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "failed": {
        "position": {
          "x": 310,
          "y": 170
        },
        "label": "NG"
      },
      "ok": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "OK(1)인가"
      },
      "passed": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "OK"
      }
    },
    "edges": {}
  }
}