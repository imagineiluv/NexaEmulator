{
  "version": "2.0",
  "metadata": {
    "id": "reference-flow-step",
    "name": "참고: 반복 한 번",
    "description": "참고 워크플로우 '참고: 변수·무작위·반복·호출'(reference-flow)이 부르는 쪽이다. 부른 쪽의 변수를 같이 쓴다.\n- {$index}는 flow.repeat가 넣은 차례, {$total+1}은 변수에 1을 더한 값이다.\n- 혼자 실행하면 $total이 없어 실패한다(var.set으로 먼저 정해야 한다).",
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
        "id": "set1",
        "typeId": "var.set",
        "joinPolicy": "all",
        "properties": {
          "name": "total",
          "value": "{$total+1}"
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
        "id": "write1",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "item": "COUNT",
          "tag": "EQ01_PROCESS_DATA",
          "value": "{$index}"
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
        "id": "log1",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "{$index}번째: 합계 {$total}, {$lot}"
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
          "nodeId": "set1",
          "portId": "out"
        },
        "to": {
          "nodeId": "write1",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "write1",
          "portId": "out"
        },
        "to": {
          "nodeId": "log1",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "log1": {
        "position": {
          "x": 580,
          "y": 60
        },
        "label": "기록"
      },
      "set1": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "합계에 1 더하기"
      },
      "write1": {
        "position": {
          "x": 310,
          "y": 60
        },
        "label": "차례를 COUNT에 쓰기"
      }
    },
    "edges": {}
  }
}