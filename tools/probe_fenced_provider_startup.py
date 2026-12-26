"""Qualify a restricted provider's stdio launch from a signed-out native core.

Development only. Creates and retains disposable state. No model turn, tool
call, account credentials, real profile config, or Desktop process is used.
The actual pinned provider advertises its catalog; its requests are not logged.
"""
import argparse
import ctypes
from ctypes import wintypes
import hashlib
import json
import os
import pathlib
import queue
import subprocess
import tempfile
import threading
import time
import uuid


class ProcessEntry(ctypes.Structure):
    _fields_ = [("dwSize", wintypes.DWORD), ("cntUsage", wintypes.DWORD),
                ("th32ProcessID", wintypes.DWORD), ("th32DefaultHeapID", ctypes.c_size_t),
                ("th32ModuleID", wintypes.DWORD), ("cntThreads", wintypes.DWORD),
                ("th32ParentProcessID", wintypes.DWORD), ("pcPriClassBase", wintypes.LONG),
                ("dwFlags", wintypes.DWORD), ("szExeFile", wintypes.WCHAR * 260)]


def parents():
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.CreateToolhelp32Snapshot.argtypes = [wintypes.DWORD, wintypes.DWORD]
    kernel.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
    kernel.Process32FirstW.argtypes = [wintypes.HANDLE, ctypes.POINTER(ProcessEntry)]
    kernel.Process32NextW.argtypes = kernel.Process32FirstW.argtypes
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    handle = kernel.CreateToolhelp32Snapshot(2, 0)
    if handle == ctypes.c_void_p(-1).value:
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        entry = ProcessEntry()
        entry.dwSize = ctypes.sizeof(entry)
        if not kernel.Process32FirstW(handle, ctypes.byref(entry)):
            raise ctypes.WinError(ctypes.get_last_error())
        result = {}
        while True:
            result[entry.th32ProcessID] = entry.th32ParentProcessID
            if not kernel.Process32NextW(handle, ctypes.byref(entry)):
                if ctypes.get_last_error() != 18:
                    raise ctypes.WinError(ctypes.get_last_error())
                break
        return result
    finally:
        kernel.CloseHandle(handle)


class PinnedProcess:
    def __init__(self, pid, expected_birth):
        self.kernel = ctypes.WinDLL("kernel32", use_last_error=True)
        self.kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
        self.kernel.OpenProcess.restype = wintypes.HANDLE
        self.kernel.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
        self.kernel.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
        self.kernel.GetExitCodeProcess.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)]
        self.kernel.CloseHandle.argtypes = [wintypes.HANDLE]
        self.pid = pid
        self.handle = self.kernel.OpenProcess(0x100000 | 0x1000, False, pid)
        if not self.handle:
            raise ctypes.WinError(ctypes.get_last_error())
        creation, exit_time, kernel_time, user_time = [wintypes.FILETIME() for _ in range(4)]
        if not self.kernel.GetProcessTimes(self.handle, ctypes.byref(creation), ctypes.byref(exit_time), ctypes.byref(kernel_time), ctypes.byref(user_time)):
            self.close()
            raise ctypes.WinError(ctypes.get_last_error())
        self.created = (creation.dwHighDateTime << 32) | creation.dwLowDateTime
        if self.created != expected_birth:
            self.close()
            raise RuntimeError("The receipt's process creation identity changed")
        if self.kernel.WaitForSingleObject(self.handle, 0) != 258:
            self.close()
            raise RuntimeError("The owned process ended before its live ancestry could be pinned")

    def observe(self):
        state = self.kernel.WaitForSingleObject(self.handle, 5000)
        if state not in (0, 258):
            raise ctypes.WinError(ctypes.get_last_error())
        code = wintypes.DWORD()
        if state == 0 and not self.kernel.GetExitCodeProcess(self.handle, ctypes.byref(code)):
            raise ctypes.WinError(ctypes.get_last_error())
        return dict(pid=self.pid, creationFileTime=self.created, ended=state == 0,
                    exitCode=code.value if state == 0 else None)

    def close(self):
        if self.handle:
            self.kernel.CloseHandle(self.handle)
            self.handle = None


def probe(core, wrapper, node, bundle):
    core, wrapper, node, bundle = [p.resolve(strict=True) for p in (core, wrapper, node, bundle)]
    with core.open("rb") as source:
        digest = hashlib.file_digest(source, "sha256").hexdigest()
    if digest != "1b282960b16ec4295ca060ea1dd3f7db6825f6d4c5f030c8e63fb78ab717c418":
        raise RuntimeError("The native core bytes are not qualified for this probe")
    run = uuid.uuid4().hex
    root = pathlib.Path(tempfile.mkdtemp(prefix="CodexDockFencedStartup-"))
    home = root / "home"
    home.mkdir()
    config = ("[mcp_servers.dock_fixture]\ncommand = " + json.dumps(str(wrapper))
              + "\nargs = " + json.dumps(["--serve-low", str(node), str(bundle)])
              + "\nstartup_timeout_sec = 20\n[mcp_servers.dock_fixture.env]\n"
              + "CODEX_DOCK_PROVIDER_FIXTURE_RUN = " + json.dumps(run) + "\n")
    (home / "config.toml").write_text(config, encoding="utf-8")
    allowed = ("SystemRoot", "SystemDrive", "COMSPEC", "PATH", "PATHEXT", "TEMP", "TMP", "USERPROFILE",
               "APPDATA", "LOCALAPPDATA", "HOMEDRIVE", "HOMEPATH", "ProgramFiles", "ProgramFiles(x86)")
    environment = {key: os.environ[key] for key in allowed if key in os.environ}
    environment.update(CODEX_HOME=str(home), CODEX_SQLITE_HOME=str(home / "sqlite"))
    process = subprocess.Popen([str(core), "app-server"], cwd=root, env=environment,
                               stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                               text=True, encoding="utf-8", creationflags=subprocess.CREATE_NO_WINDOW)
    messages = queue.Queue()
    def read():
        try:
            for line in process.stdout:
                messages.put(json.loads(line))
        finally:
            messages.put(None)
    threading.Thread(target=read, daemon=True).start()
    # Never retain private provider/native diagnostic bodies.
    def drain():
        for _ in process.stderr:
            pass
    threading.Thread(target=drain, daemon=True).start()
    events = []
    def call(identifier, method, parameters):
        process.stdin.write(json.dumps({"id": identifier, "method": method, "params": parameters}) + "\n")
        process.stdin.flush()
        deadline = time.monotonic() + 30
        while time.monotonic() < deadline:
            message = messages.get(timeout=max(0.01, deadline - time.monotonic()))
            if message is None:
                raise RuntimeError("Owned native metadata connection ended")
            if message.get("method") == "mcpServer/startupStatus/updated":
                value = message.get("params", {})
                events.append({key: value.get(key) for key in ("name", "threadId", "environmentId", "status")})
            if message.get("id") == identifier:
                if "error" in message:
                    raise RuntimeError("Owned metadata request failed: " + method)
                return message.get("result", {})
        raise TimeoutError("Owned metadata response is unavailable")
    receipts = []
    pins = []
    result = None
    try:
        call(1, "initialize", {"clientInfo": {"name": "codex_dock_fenced_startup", "version": "1"}, "capabilities": {"experimentalApi": True}})
        process.stdin.write('{"method":"initialized","params":{}}\n')
        process.stdin.flush()
        actual = call(2, "config/read", {"cwd": str(root), "includeLayers": False})
        if set(actual.get("config", {}).get("mcp_servers", {})) != {"dock_fixture"}:
            raise RuntimeError("Owned native configuration contains unexpected providers")
        entries = []
        for index in range(2):
            started = call(3 + 2 * index, "thread/start", {"cwd": str(root), "ephemeral": True})
            catalog = call(4 + 2 * index, "mcpServerStatus/list", {"serverName": "dock_fixture", "threadId": started["thread"]["id"], "detail": "toolsAndAuthOnly"})
            page = catalog.get("data", [])
            if catalog.get("nextCursor") is not None or len(page) != 1 or len(page[0].get("tools", {})) != 1 or page[0].get("runtimeStatus") != "connected":
                raise RuntimeError("Restricted provider catalog did not connect exactly once for this chat")
            entries.append({"runtimeStatus": "connected", "toolCount": 1})
        for path in pathlib.Path(tempfile.gettempdir()).glob("CodexDockProviderFence-*/transport-start.json"):
            value = json.loads(path.read_text(encoding="utf-8"))
            if value.get("run") == run:
                receipts.append((path.parent, value))
        if len(receipts) < 2 or any(not item[1].get("restrictedTokenValid") for item in receipts):
            raise RuntimeError("Missing restricted launch receipts for the two disposable chats")
        mapping = parents()
        if any(mapping.get(value["wrapperPid"]) != process.pid or mapping.get(value["pid"]) != value["wrapperPid"] for _, value in receipts):
            raise RuntimeError("Live wrapper/provider ancestry does not match the owned native core")
        # Keep process query/synchronization handles, never native job handles.
        # These remain meaningful after the native parent removes a child.
        for _, value in receipts:
            pins.append(PinnedProcess(value["wrapperPid"], value["wrapperBirthFileTime"]))
            pins.append(PinnedProcess(value["pid"], value["birthFileTime"]))
        mapping = parents()
        if any(mapping.get(value["wrapperPid"]) != process.pid or mapping.get(value["pid"]) != value["wrapperPid"] for _, value in receipts):
            raise RuntimeError("The live ancestry changed while process handles were being pinned")
        result = dict(fixtureRoot=str(root), run=run, backendPid=process.pid, coreSha256=digest, entries=entries,
                      events=events, restrictedLaunches=len(receipts), liveAncestryMatched=True,
                      modelRequests=0, toolCalls=0, productionQualified=False)
    finally:
        process.stdin.close()
        try:
            process.wait(timeout=8)
        except subprocess.TimeoutExpired:
            # Only the exact Popen-owned, signed-out metadata backend is stopped.
            process.terminate()
            process.wait(timeout=5)
        observations = []
        try:
            observations = [pin.observe() for pin in pins]
        finally:
            for pin in pins:
                pin.close()
    if result is not None:
        exits = [json.loads((path / "transport-exit.json").read_text(encoding="utf-8")) for path, _ in receipts if (path / "transport-exit.json").exists()]
        result["transportExitReceipts"] = len(exits)
        result["nativeShutdown"] = observations
        result["allPinnedProcessesEnded"] = len(observations) == 2 * len(receipts) and all(value["ended"] for value in observations)
        result["gracefulProviderExits"] = len(exits) == len(receipts) and all(value.get("exitCode") == 0 and value.get("outputDrained") and value.get("inputEnded") for value in exits)
        (root / "result.json").write_text(json.dumps(result), encoding="utf-8")
        print(json.dumps(result), flush=True)
        if not result["allPinnedProcessesEnded"]:
            raise RuntimeError("The owned native shutdown left a pinned wrapper/provider process running")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--core", type=pathlib.Path, required=True)
    parser.add_argument("--wrapper", type=pathlib.Path, required=True)
    parser.add_argument("--node", type=pathlib.Path, required=True)
    parser.add_argument("--bundle", type=pathlib.Path, required=True)
    args = parser.parse_args()
    probe(args.core, args.wrapper, args.node, args.bundle)
