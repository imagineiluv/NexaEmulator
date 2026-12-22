{
  "version": "2.0",
  "metadata": {
    "id": "port-move",
    "name": "포트 이동 요청 응답",
    "description": "클라이언트가 어느 포트의 이동 요청이든 1로 쓰면 그 포트로 답한다. 트리거 태그의 {$port}에 쓰인 블록의 번호(01, 02)가 들어가고, 포트마다 따로 돈다.",
    "extensions": {
      "nexa.plcemu": {
        "trigger": { "on": "write", "tag": "PORT_MOVE_REQUEST_{$port}_BLOCK", "item": "REQ", "op": "eq", "value": "1", "source": "client", "whileRunning": "queue" }
      }
    }
  },
  "graph": {
    "nodes": [
      { "id": "save", "typeId": "plc.copy", "joinPolicy": "all",
        "properties": { "fromTag": "PORT_MOVE_REQUEST_{$port}_BLOCK", "fromItem": "CARR_ID", "tag": "PORT_STATE_{$port}_BLOCK", "item": "CARR_ID" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] },
      { "id": "reply", "typeId": "plc.write", "joinPolicy": "all",
        "properties": { "tag": "PORT_MOVE_REPLY_{$port}_BLOCK", "writes": "RESULT = 1\nREPLY = 1" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] },
      { "id": "wait-off", "typeId": "plc.wait", "joinPolicy": "all",
        "properties": { "tag": "{$triggerBlock}", "item": "REQ", "op": "eq", "value": "0", "timeoutMs": 5000 },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "matched", "direction": "output" }, { "id": "timeout", "direction": "output" } ] },
      { "id": "reply-off", "typeId": "plc.write", "joinPolicy": "any",
        "properties": { "tag": "PORT_MOVE_REPLY_{$port}_BLOCK", "writes": "REPLY = 0" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] }
    ],
    "edges": [
      { "id": "e1", "from": { "nodeId": "save", "portId": "out" }, "to": { "nodeId": "reply", "portId": "in" } },
      { "id": "e2", "from": { "nodeId": "reply", "portId": "out" }, "to": { "nodeId": "wait-off", "portId": "in" } },
      { "id": "e3", "from": { "nodeId": "wait-off", "portId": "matched" }, "to": { "nodeId": "reply-off", "portId": "in" } },
      { "id": "e4", "from": { "nodeId": "wait-off", "portId": "timeout" }, "to": { "nodeId": "reply-off", "portId": "in" } }
    ]
  }
}
