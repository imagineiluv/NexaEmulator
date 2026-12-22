{
  "version": "2.0",
  "metadata": {
    "id": "port-init",
    "name": "포트 초기값",
    "description": "장치가 시작할 때 포트마다 초기값을 쓴다. 포트 번호 1, 2를 변수 port에 차례로 넣어 '포트 하나 초기값'을 두 번 부른다.",
    "extensions": {
      "nexa.plcemu": { "trigger": { "on": "startup" } }
    }
  },
  "graph": {
    "nodes": [
      { "id": "each", "typeId": "flow.repeat", "joinPolicy": "all",
        "properties": { "workflow": "port-init-one", "items": "1,2", "index": "port" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "done", "direction": "output" }, { "id": "failed", "direction": "output" } ] }
    ],
    "edges": []
  }
}
