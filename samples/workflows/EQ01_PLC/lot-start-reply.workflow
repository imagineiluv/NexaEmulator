{
  "version": "2.0",
  "metadata": {
    "id": "lot-start-reply",
    "name": "LOT 시작 요청 응답",
    "description": "클라이언트가 LOT_START_REQ.REQ를 1로 쓰면 수량을 보고 RESULT(1 정상, 2 거절)와 REPLY=1을 쓴다. 클라이언트가 REQ를 0으로 내리면 응답도 내린다.",
    "extensions": {
      "nexa.plcemu": { "trigger": { "on": "write", "tag": "EQ01_LOT_START_REQ", "item": "REQ", "op": "eq", "value": "1", "source": "client" } }
    }
  },
  "graph": {
    "nodes": [
      { "id": "check1", "typeId": "plc.check", "joinPolicy": "all",
        "properties": { "tag": "EQ01_LOT_START_REQ", "item": "QTY", "op": "gt", "value": "0" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "true", "direction": "output" }, { "id": "false", "direction": "output" } ] },
      { "id": "ok", "typeId": "plc.write", "joinPolicy": "all",
        "properties": { "tag": "EQ01_LOT_START_REPLY", "item": "RESULT", "value": "1" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] },
      { "id": "ng", "typeId": "plc.write", "joinPolicy": "all",
        "properties": { "tag": "EQ01_LOT_START_REPLY", "item": "RESULT", "value": "2" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] },
      { "id": "reply_on", "typeId": "plc.write", "joinPolicy": "any",
        "properties": { "tag": "EQ01_LOT_START_REPLY", "item": "REPLY", "value": "1" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] },
      { "id": "wait_req_off", "typeId": "plc.wait", "joinPolicy": "all",
        "properties": { "tag": "EQ01_LOT_START_REQ", "item": "REQ", "op": "eq", "value": "0", "timeoutMs": 5000 },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "matched", "direction": "output" }, { "id": "timeout", "direction": "output" } ] },
      { "id": "log_timeout", "typeId": "log", "joinPolicy": "all",
        "properties": { "message": "클라이언트가 5초 안에 REQ를 내리지 않았다. 응답을 내린다." },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] },
      { "id": "reply_off", "typeId": "plc.write", "joinPolicy": "any",
        "properties": { "tag": "EQ01_LOT_START_REPLY", "value": "0,0" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] }
    ],
    "edges": [
      { "id": "e1", "from": { "nodeId": "check1", "portId": "true" }, "to": { "nodeId": "ok", "portId": "in" } },
      { "id": "e2", "from": { "nodeId": "check1", "portId": "false" }, "to": { "nodeId": "ng", "portId": "in" } },
      { "id": "e3", "from": { "nodeId": "ok", "portId": "out" }, "to": { "nodeId": "reply_on", "portId": "in" } },
      { "id": "e4", "from": { "nodeId": "ng", "portId": "out" }, "to": { "nodeId": "reply_on", "portId": "in" } },
      { "id": "e5", "from": { "nodeId": "reply_on", "portId": "out" }, "to": { "nodeId": "wait_req_off", "portId": "in" } },
      { "id": "e6", "from": { "nodeId": "wait_req_off", "portId": "matched" }, "to": { "nodeId": "reply_off", "portId": "in" } },
      { "id": "e7", "from": { "nodeId": "wait_req_off", "portId": "timeout" }, "to": { "nodeId": "log_timeout", "portId": "in" } },
      { "id": "e8", "from": { "nodeId": "log_timeout", "portId": "out" }, "to": { "nodeId": "reply_off", "portId": "in" } }
    ]
  }
}
