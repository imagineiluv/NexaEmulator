{
  "version": "2.0",
  "metadata": {
    "id": "reference-flow",
    "name": "참고: 변수·무작위·반복·호출",
    "description": "변수·무작위·확률·반복·호출 노드를 한 번씩 써 본 참고용이다. 화면에서 \"실행\"으로 돌리고 진행 탭에서 본다.\n- 변수: var.set(값을 넣는다), var.random(최소~최대 정수), var.check(true/false). 값·기록·조건에 {$이름}, {$이름+1}로 쓰고, 조건에서는 $이름 = 값처럼 본다. 변수는 실행마다 새로 생긴다.\n- 확률 갈림(flow.chance): 정한 %로 yes, 아니면 no. 가끔 나는 알람·불량을 흉내 낸다.\n- 반복(flow.repeat)·호출(flow.call): 연결선은 되돌아갈 수 없어 반복할 부분은 다른 워크플로우(여기서는 reference-flow-step)로 두고 부른다. 부른 쪽은 이 실행의 변수를 같이 쓴다. 횟수(0이면 조건이 참인 동안)와 돌 때마다 볼 조건(while)을 적는다. 호출은 8단계까지.",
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
      },
      {
        "id": "random1",
        "typeId": "var.random",
        "joinPolicy": "all",
        "properties": {
          "max": 24,
          "min": 1,
          "name": "qty"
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
        "id": "set2",
        "typeId": "var.set",
        "joinPolicy": "all",
        "properties": {
          "name": "lot",
          "value": "LOT-{$qty}"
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
        "id": "repeat1",
        "typeId": "flow.repeat",
        "joinPolicy": "all",
        "properties": {
          "count": 3,
          "workflow": "reference-flow-step"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "done",
            "direction": "output"
          },
          {
            "id": "failed",
            "direction": "output"
          }
        ]
      },
      {
        "id": "call1",
        "typeId": "flow.call",
        "joinPolicy": "all",
        "properties": {
          "workflow": "reference-flow-step"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "out",
            "direction": "output"
          },
          {
            "id": "failed",
            "direction": "output"
          }
        ]
      },
      {
        "id": "repeat2",
        "typeId": "flow.repeat",
        "joinPolicy": "all",
        "properties": {
          "count": 0,
          "index": "i",
          "while": "$i <= 2; EQ01_STATUS.MODE >= 0",
          "workflow": "reference-flow-step"
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "done",
            "direction": "output"
          },
          {
            "id": "failed",
            "direction": "output"
          }
        ]
      },
      {
        "id": "check1",
        "typeId": "var.check",
        "joinPolicy": "all",
        "properties": {
          "name": "total",
          "op": "ge",
          "value": "6"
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
        "id": "chance1",
        "typeId": "flow.chance",
        "joinPolicy": "all",
        "properties": {
          "percent": 20
        },
        "ports": [
          {
            "id": "in",
            "direction": "input"
          },
          {
            "id": "yes",
            "direction": "output"
          },
          {
            "id": "no",
            "direction": "output"
          }
        ]
      },
      {
        "id": "log1",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "20%에 걸렸다: 알람이나 불량을 흉내 내는 자리다. {$lot}"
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
        "id": "log2",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "보통: {$lot}, 수량 {$qty}, 합계 {$total}"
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
        "id": "log3",
        "typeId": "log",
        "joinPolicy": "all",
        "properties": {
          "message": "합계가 모자라거나 부른 쪽이 실패했다: 합계 {$total}"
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
          "nodeId": "random1",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "random1",
          "portId": "out"
        },
        "to": {
          "nodeId": "set2",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "set2",
          "portId": "out"
        },
        "to": {
          "nodeId": "repeat1",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "repeat1",
          "portId": "done"
        },
        "to": {
          "nodeId": "call1",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "call1",
          "portId": "out"
        },
        "to": {
          "nodeId": "repeat2",
          "portId": "in"
        }
      },
      {
        "id": "e6",
        "from": {
          "nodeId": "repeat2",
          "portId": "done"
        },
        "to": {
          "nodeId": "check1",
          "portId": "in"
        }
      },
      {
        "id": "e7",
        "from": {
          "nodeId": "check1",
          "portId": "true"
        },
        "to": {
          "nodeId": "chance1",
          "portId": "in"
        }
      },
      {
        "id": "e8",
        "from": {
          "nodeId": "chance1",
          "portId": "yes"
        },
        "to": {
          "nodeId": "log1",
          "portId": "in"
        }
      },
      {
        "id": "e9",
        "from": {
          "nodeId": "chance1",
          "portId": "no"
        },
        "to": {
          "nodeId": "log2",
          "portId": "in"
        }
      },
      {
        "id": "e10",
        "from": {
          "nodeId": "check1",
          "portId": "false"
        },
        "to": {
          "nodeId": "log3",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "call1": {
        "position": {
          "x": 1120,
          "y": 40
        },
        "label": "한 번 더 호출"
      },
      "chance1": {
        "position": {
          "x": 580,
          "y": 200
        },
        "label": "20% 확률 갈림"
      },
      "check1": {
        "position": {
          "x": 310,
          "y": 240
        },
        "label": "합계 확인(≥ 6)"
      },
      "log1": {
        "position": {
          "x": 850,
          "y": 160
        },
        "label": "yes: 가끔 나는 일"
      },
      "log2": {
        "position": {
          "x": 850,
          "y": 270
        },
        "label": "no: 보통"
      },
      "log3": {
        "position": {
          "x": 580,
          "y": 360
        },
        "label": "거짓·실패"
      },
      "random1": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "무작위 수량(1~24)"
      },
      "repeat1": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "3번 반복"
      },
      "repeat2": {
        "position": {
          "x": 40,
          "y": 240
        },
        "label": "조건이 참인 동안(차례 i ≤ 2)"
      },
      "set1": {
        "position": {
          "x": 40,
          "y": 40
        },
        "label": "합계 0으로"
      },
      "set2": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "변수로 글 만들기"
      }
    },
    "edges": {}
  }
}