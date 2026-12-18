{
  "version": "2.0",
  "metadata": {
    "id": "startup-init",
    "name": "시작 초기값",
    "description": "장치가 시작할 때 운전 모드, RUN, READY와 공정 데이터 초기값을 쓴다.",
    "extensions": {
      "nexa.plcemu": { "trigger": { "on": "startup" } }
    }
  },
  "graph": {
    "nodes": [
      { "id": "mode", "typeId": "plc.write", "joinPolicy": "all",
        "properties": { "tag": "EQ01_STATUS", "item": "MODE", "value": "1" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] },
      { "id": "run", "typeId": "plc.write", "joinPolicy": "all",
        "properties": { "tag": "EQ01_STATUS", "item": "RUN", "value": "1" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] },
      { "id": "ready", "typeId": "plc.write", "joinPolicy": "all",
        "properties": { "tag": "EQ01_SIGNAL", "item": "READY", "value": "1" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] },
      { "id": "temp", "typeId": "plc.write", "joinPolicy": "all",
        "properties": { "tag": "EQ01_PROCESS_DATA", "item": "TEMPERATURE", "value": "255E-1" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] }
    ],
    "edges": [
      { "id": "e1", "from": { "nodeId": "mode", "portId": "out" }, "to": { "nodeId": "run", "portId": "in" } },
      { "id": "e2", "from": { "nodeId": "run", "portId": "out" }, "to": { "nodeId": "ready", "portId": "in" } },
      { "id": "e3", "from": { "nodeId": "ready", "portId": "out" }, "to": { "nodeId": "temp", "portId": "in" } }
    ]
  }
}
