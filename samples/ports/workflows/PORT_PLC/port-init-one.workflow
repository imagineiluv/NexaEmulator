{
  "version": "2.0",
  "metadata": {
    "id": "port-init-one",
    "name": "포트 하나 초기값",
    "description": "변수 port(1, 2)가 가리키는 포트의 블록에 쓴다. {$port:00}은 1을 01로 맞춘다. '포트 초기값'이 부른다.",
    "extensions": {
      "nexa.plcemu": { "trigger": { "on": "manual" } }
    }
  },
  "graph": {
    "nodes": [
      { "id": "state", "typeId": "plc.write", "joinPolicy": "all",
        "properties": { "tag": "PORT_STATE_{$port:00}_BLOCK", "writes": "CARR_ID = CARR-{$port:000}\nQTY = 25\nSTATE = 1" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] },
      { "id": "note", "typeId": "log", "joinPolicy": "all",
        "properties": { "message": "포트 {$port:00}에 {PORT_STATE_{$port:00}_BLOCK.CARR_ID}가 있다." },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] }
    ],
    "edges": [
      { "id": "e1", "from": { "nodeId": "state", "portId": "out" }, "to": { "nodeId": "note", "portId": "in" } }
    ]
  }
}
