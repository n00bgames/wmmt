"""Run against a Release build. Uses anonymous pipes as a local MCP client."""
import json
import os
import pathlib
import subprocess
import sys

path = pathlib.Path(__file__).resolve().parent
exe = path / 'Release' / 'WMMT.exe'
test = subprocess.Popen([exe, '--mcp'], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                        stderr=subprocess.PIPE, encoding='utf8', text=True)

def call(method, params=None, identifier=1):
    packet = dict(jsonrpc="2.0", method=method, params=params or {})
    if identifier is not None:
        packet['id'] = identifier
    test.stdin.write(json.dumps(packet) + '\n')
    test.stdin.flush()
    if identifier is None:
        return
    line = test.stdout.readline()
    assert line, (test.poll(), test.stderr.read(300))
    response = json.loads(line)
    assert response['id'] == identifier and 'result' in response, response
    return response['result']

try:
    assert call("initialize", {"protocolVersion": "2025-11-25", "capabilities": {}, "clientInfo":{"name":"smoke","version":"1"}})["protocolVersion"] == "2025-11-25"
    call("notifications/initialized", identifier=None)
    tools = call("tools/list")['tools']
    assert len(tools) == 6 and all(t['annotations']['readOnlyHint'] for t in tools)
    print("Handshake and tool discovery passed")
    for tool in tools:
        name = tool["name"]
        if "--live" not in sys.argv and name in ("wmmt_history","wmmt_apps"):
            continue
        r = call("tools/call", {"name": name, "arguments": {}})
        assert not r.get("isError"), r
        obj = r["structuredContent"]
        if name=="wmmt_network":
            assert obj["Network"]["Links"]
            print(obj["Network"]["State"],obj["traps"]["Status"])
        assert obj == json.loads(r["content"][0]["text"])
        if name == "wmmt_status":
            assert obj["Total"] > 0
            print(obj["Gpu"]["Name"],obj["Gpu"]["ThreeD"],obj["FileUsed"])
        if name == "wmmt_ai":
            print([(a["Provider"], a["State"]) for a in obj["engines"]])
        if name in ("wmmt_history", "wmmt_apps","wmmt_processes"):
            assert obj.get("data") or obj.get("apps") or obj.get("processes")
        print(name, "passed")
    assert call("tools/call", {"name":"wmmt_processes","arguments":{"limit":0}})["isError"]
    print("Invalid limit rejected")
    for query, expected in [(f"parent:{os.getpid()}", test.pid), (f"child:{test.pid}", os.getpid())]:
        rows = call("tools/call", {"name":"wmmt_processes","arguments":{"filter":query}})["structuredContent"]["processes"]
        assert expected in [row["Id"] for row in rows], (query, rows)
    print("Verified both directions of parent/child search")
finally:
    test.stdin.close()
    test.wait(timeout=8)
    assert test.returncode == 0
