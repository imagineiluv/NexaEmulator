{
  "version": "2.0",
  "metadata": {
    "id": "startup-init",
    "name": "시작 초기값",
    "description": "장치가 시작할 때 공정 데이터 초기값, 운전 모드, RUN, READY를 한 노드로 쓴다. 블록마다 한 번에 쓰고, READY는 마지막 줄이라 마지막에 켜진다.",
    "extensions": {
      "nexa.plcemu": { "trigger": { "on": "startup" } }
    }
  },
  "graph": {
    "nodes": [
      { "id": "init", "typeId": "plc.write", "joinPolicy": "all",
        "properties": { "writes": "PROCESS_DATA.TEMPERATURE = 255E-1\nEQ_STATUS.MODE = 1\nEQ_STATUS.RUN = 1\nEQ_SIGNAL.READY = 1" },
        "ports": [ { "id": "in", "direction": "input" }, { "id": "out", "direction": "output" } ] }
    ],
    "edges": []
  }
}
