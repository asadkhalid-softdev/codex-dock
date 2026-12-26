"""Observe native MCP startup with an isolated home and a no-tools fixture.

Never reads account credentials, starts a model turn, or changes user config.
Only the fixture's counters and sanitized startup states are reported.
"""
import argparse
import hashlib
import json
import os
import pathlib
import queue
import subprocess
import sys
import tempfile
import threading
import time


def fixture(report):
    report = report.with_name(report.stem + "." + str(os.getpid()) + report.suffix)
    counts = dict(pid=os.getpid(), parent_pid=os.getppid(), initialize=0, tools_list=0, tools_call=0)
    for line in sys.stdin:
        value = json.loads(line)
        method = value.get("method")
        if "id" not in value:
            continue
        if method == "initialize":
            counts["initialize"] += 1
            result = dict(protocolVersion=value.get("params", {}).get("protocolVersion", "2024-11-05"),
                          capabilities={"tools": {}}, serverInfo={"name": "codex-dock-startup-fixture", "version": "1"})
        elif method == "tools/list":
            counts["tools_list"] += 1
            result = {"tools": []}
        elif method == "ping":
            result = {}
        else:
            if method == "tools/call":
                counts["tools_call"] += 1
            report.write_text(json.dumps(counts), encoding="utf-8")
            print(json.dumps({"jsonrpc": "2.0", "id": value["id"], "error": {"code": -32601, "message": "Fixture exposes no execution tools"}}), flush=True)
            continue
        report.write_text(json.dumps(counts), encoding="utf-8")
        print(json.dumps({"jsonrpc": "2.0", "id": value["id"], "result": result}), flush=True)


def probe(core, thread_scope=False, two_chats=False, full_inventory=False):
    core = core.resolve(strict=True)
    digest = hashlib.sha256()
    with core.open("rb") as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(chunk)
    with tempfile.TemporaryDirectory(prefix="CodexDockMcpStartup-") as temporary:
        root = pathlib.Path(temporary).resolve()
        if root.parent != pathlib.Path(tempfile.gettempdir()).resolve() or not root.name.startswith("CodexDockMcpStartup-"):
            raise RuntimeError("Unexpected disposable test directory")
        home = root / "home"
        home.mkdir()
        counters = root / "fixture-counters.json"
        config = "[mcp_servers.dock_fixture]\ncommand = " + json.dumps(sys.executable) + "\nargs = " + json.dumps([str(pathlib.Path(__file__).resolve()), "--fixture", str(counters)]) + "\nstartup_timeout_sec = 10\n"
        (home / "config.toml").write_text(config, encoding="utf-8")
        # Do not inherit API keys, account tokens, injection settings, runtime
        # overrides, or another profile's configuration into the fixture core.
        allowed = ("SystemRoot", "SystemDrive", "COMSPEC", "PATH", "PATHEXT", "TEMP", "TMP", "USERPROFILE",
                   "APPDATA", "LOCALAPPDATA", "HOMEDRIVE", "HOMEPATH", "ProgramFiles", "ProgramFiles(x86)")
        environment = {key: os.environ[key] for key in allowed if key in os.environ}
        environment.update(CODEX_HOME=str(home), CODEX_SQLITE_HOME=str(home / "sqlite"))
        process = subprocess.Popen([str(core), "app-server"], cwd=root, env=environment,
                                   stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                   text=True, encoding="utf-8", creationflags=subprocess.CREATE_NO_WINDOW)
        messages = queue.Queue()
        def read():
            for line in process.stdout:
                messages.put(json.loads(line))
            messages.put(None)
        threading.Thread(target=read, daemon=True).start()
        def drain_errors():
            for _ in process.stderr:
                pass
        threading.Thread(target=drain_errors, daemon=True).start()
        events = []
        def call(identifier, method, parameters):
            process.stdin.write(json.dumps({"id": identifier, "method": method, "params": parameters}) + "\n")
            process.stdin.flush()
            deadline = time.monotonic() + 25
            while time.monotonic() < deadline:
                message = messages.get(timeout=max(0.01, deadline - time.monotonic()))
                if message is None:
                    raise RuntimeError("Native metadata connection ended")
                if message.get("method") == "mcpServer/startupStatus/updated":
                    params = message.get("params", {})
                    events.append({key: params.get(key) for key in ("name", "threadId", "environmentId", "status")})
                if message.get("id") == identifier:
                    if "error" in message:
                        raise RuntimeError("Native metadata method failed: " + method + " code=" + str(message["error"].get("code")))
                    return message.get("result", {})
            raise TimeoutError("Native provider metadata did not arrive")
        try:
            call(1, "initialize", {"clientInfo": {"name": "codex_dock_provider_probe", "version": "1"}, "capabilities": {"experimentalApi": True}})
            process.stdin.write('{"method":"initialized","params":{}}\n')
            process.stdin.flush()
            config = call(2, "config/read", {"cwd": str(root), "includeLayers": False})
            if set(config.get("config", {}).get("mcp_servers", {})) != {"dock_fixture"}:
                raise RuntimeError("Disposable config does not contain exactly the owned fixture server")
            parameters = {"detail": "toolsAndAuthOnly"}
            if not full_inventory:
                parameters["serverName"] = "dock_fixture"
            identifier = 3
            if thread_scope:
                # Disposable, unauthenticated fixture state only: creates no
                # user-owned account chat and never sends turn/start or input.
                started = call(3, "thread/start", {"cwd": str(root), "ephemeral": True})
                parameters["threadId"] = started["thread"]["id"]
                identifier = 4
            result = call(identifier, "mcpServerStatus/list", parameters)
            entries = result.get("data", [])
            second_entries = None
            second_more_pages = None
            if two_chats:
                started = call(5, "thread/start", {"cwd": str(root), "ephemeral": True})
                second_parameters = dict(parameters, threadId=started["thread"]["id"])
                second = call(6, "mcpServerStatus/list", second_parameters)
                second_more_pages = second.get("nextCursor") is not None
                second_entries = [{"name": entry.get("name"), "runtimeStatus": entry.get("runtimeStatus"), "toolCount": len(entry.get("tools", {}))} for entry in second.get("data", [])]
            fixtures = [json.loads(path.read_text(encoding="utf-8")) for path in sorted(root.glob("fixture-counters.*.json"))]
            summary = dict(coreSha256=digest.hexdigest(), backendPid=process.pid, threadScoped=thread_scope, fullInventory=full_inventory, morePages=result.get("nextCursor") is not None, events=events, entries=[{"name": entry.get("name"), "runtimeStatus": entry.get("runtimeStatus"), "toolCount": len(entry.get("tools", {}))} for entry in entries],
                           secondEntries=second_entries, secondMorePages=second_more_pages, fixtures=fixtures)
            print(json.dumps(summary), flush=True)
            if not fixtures or any(item["tools_call"] != 0 for item in fixtures):
                raise RuntimeError("Fixture startup was not observed without execution")
        finally:
            process.stdin.close()
            try:
                process.wait(timeout=8)
            except subprocess.TimeoutExpired:
                # Only this disposable metadata backend is stopped, never Desktop.
                process.terminate()
                process.wait(timeout=5)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    modes = parser.add_mutually_exclusive_group(required=True)
    modes.add_argument("--fixture", type=pathlib.Path)
    modes.add_argument("--probe", type=pathlib.Path)
    parser.add_argument("--thread-scope", action="store_true")
    parser.add_argument("--two-chats", action="store_true")
    parser.add_argument("--full-inventory", action="store_true")
    args = parser.parse_args()
    if args.fixture:
        fixture(args.fixture)
    else:
        probe(args.probe, args.thread_scope or args.two_chats, args.two_chats, args.full_inventory)
