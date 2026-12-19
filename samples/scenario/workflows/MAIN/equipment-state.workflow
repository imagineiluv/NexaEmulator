{
  "version": "2.0",
  "metadata": {
    "id": "equipment-state",
    "name": "수동: 설비 상태 바꾸기(대기 → 가동 → 정지 → PM)",
    "description": "누를 때마다 EQUIPMENT_STATE를 다음 값으로 바꾼다: 3 대기 → 1 가동 → 2 정지 → 4 PM → 3 대기.\n클라이언트는 바뀔 때마다 호스트에 설비 상태를 보고한다. 5(엔지니어 모드) 같은 다른 값은 무시한다. 다른 장치에 쓰려면 이 파일을 그 장치의 폴더에 복사한다.",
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
        "id": "is_idle",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "EQUIPMENT_STATE_BLOCK",
          "value": "3"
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
        "id": "is_run",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "EQUIPMENT_STATE_BLOCK",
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
        "id": "is_stop",
        "typeId": "plc.check",
        "joinPolicy": "all",
        "properties": {
          "op": "eq",
          "tag": "EQUIPMENT_STATE_BLOCK",
          "value": "2"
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
        "id": "to_run",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EQUIPMENT_STATE_BLOCK",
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
      },
      {
        "id": "to_stop",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EQUIPMENT_STATE_BLOCK",
          "value": "2"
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
        "id": "to_pm",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EQUIPMENT_STATE_BLOCK",
          "value": "4"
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
        "id": "to_idle",
        "typeId": "plc.write",
        "joinPolicy": "all",
        "properties": {
          "tag": "EQUIPMENT_STATE_BLOCK",
          "value": "3"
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
        "id": "done",
        "typeId": "log",
        "joinPolicy": "any",
        "properties": {
          "message": "설비 상태 = {EQUIPMENT_STATE_BLOCK}."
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
          "nodeId": "is_idle",
          "portId": "true"
        },
        "to": {
          "nodeId": "to_run",
          "portId": "in"
        }
      },
      {
        "id": "e2",
        "from": {
          "nodeId": "to_run",
          "portId": "out"
        },
        "to": {
          "nodeId": "done",
          "portId": "in"
        }
      },
      {
        "id": "e3",
        "from": {
          "nodeId": "is_idle",
          "portId": "false"
        },
        "to": {
          "nodeId": "is_run",
          "portId": "in"
        }
      },
      {
        "id": "e4",
        "from": {
          "nodeId": "is_run",
          "portId": "true"
        },
        "to": {
          "nodeId": "to_stop",
          "portId": "in"
        }
      },
      {
        "id": "e5",
        "from": {
          "nodeId": "to_stop",
          "portId": "out"
        },
        "to": {
          "nodeId": "done",
          "portId": "in"
        }
      },
      {
        "id": "e6",
        "from": {
          "nodeId": "is_run",
          "portId": "false"
        },
        "to": {
          "nodeId": "is_stop",
          "portId": "in"
        }
      },
      {
        "id": "e7",
        "from": {
          "nodeId": "is_stop",
          "portId": "true"
        },
        "to": {
          "nodeId": "to_pm",
          "portId": "in"
        }
      },
      {
        "id": "e8",
        "from": {
          "nodeId": "to_pm",
          "portId": "out"
        },
        "to": {
          "nodeId": "done",
          "portId": "in"
        }
      },
      {
        "id": "e9",
        "from": {
          "nodeId": "is_stop",
          "portId": "false"
        },
        "to": {
          "nodeId": "to_idle",
          "portId": "in"
        }
      },
      {
        "id": "e10",
        "from": {
          "nodeId": "to_idle",
          "portId": "out"
        },
        "to": {
          "nodeId": "done",
          "portId": "in"
        }
      }
    ]
  },
  "editor": {
    "version": "1.0",
    "nodes": {
      "done": {
        "position": {
          "x": 1120,
          "y": 102
        },
        "label": "끝(any)"
      },
      "is_idle": {
        "position": {
          "x": 40,
          "y": 102
        },
        "label": "지금 대기(3)인가"
      },
      "is_run": {
        "position": {
          "x": 310,
          "y": 164
        },
        "label": "가동(1)인가"
      },
      "is_stop": {
        "position": {
          "x": 580,
          "y": 164
        },
        "label": "정지(2)인가"
      },
      "to_idle": {
        "position": {
          "x": 850,
          "y": 164
        },
        "label": "그 밖: 대기 = 3"
      },
      "to_pm": {
        "position": {
          "x": 850,
          "y": 40
        },
        "label": "PM = 4"
      },
      "to_run": {
        "position": {
          "x": 310,
          "y": 40
        },
        "label": "가동 = 1"
      },
      "to_stop": {
        "position": {
          "x": 580,
          "y": 40
        },
        "label": "정지 = 2"
      }
    },
    "edges": {}
  }
}