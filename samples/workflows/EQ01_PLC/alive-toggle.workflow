{
  "version": "2.0",
  "metadata": {
    "id": "alive-toggle",
    "name": "살아 있음 비트 토글",
    "description": "1초마다 EQ_STATUS.ALIVE를 뒤집는다.",
    "extensions": {
      "nexa.plcemu": { "trigger": { "on": "interval", "intervalMs": 1000 } }
    }
  },
  "graph": {
    "nodes": [
      { "id": "check1", "typeId": "plc.check", "joinPolicy": "all",
        "properties": { "tag": "EQ01_STATUS", "item": "ALIVE", "op": "eq", "value": "1" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "true", "direction": "output" }, { "id": "false", "direction": "output" } ] },
      { "id": "off", "typeId": "plc.write", "joinPolicy": "all",
        "properties": { "tag": "EQ01_STATUS", "item": "ALIVE", "value": "0" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] },
      { "id": "on", "typeId": "plc.write", "joinPolicy": "all",
        "properties": { "tag": "EQ01_STATUS", "item": "ALIVE", "value": "1" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] }
    ],
    "edges": [
      { "id": "e1", "from": { "nodeId": "check1", "portId": "true" }, "to": { "nodeId": "off", "portId": "in" } },
      { "id": "e2", "from": { "nodeId": "check1", "portId": "false" }, "to": { "nodeId": "on", "portId": "in" } }
    ]
  }
}
