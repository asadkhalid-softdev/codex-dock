"""Bounded feasibility check of passive job membership around an isolated core.

No Desktop attachment, account-home copy, authentication operation, model turn,
approval decision, setup/provisioning call, or installed configuration change.
It deliberately does not qualify atomic startup coverage or production handoff.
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
import threading
import time
import uuid


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("core", type=pathlib.Path)
    parser.add_argument("inspector", type=pathlib.Path)
    parser.add_argument("powershell", type=pathlib.Path)
    parser.add_argument("output_root", type=pathlib.Path)
    args = parser.parse_args()
    with args.core.open("rb") as core_file:
        if hashlib.file_digest(core_file, "sha256").hexdigest() != "c1ef067ded4f73a84d01bef762949b2003e0d69a12d08397b362b343c199d20a":
            raise ValueError("Core does not match the pinned development baseline")
    directory = args.output_root.resolve() / ("native-containment-" + uuid.uuid4().hex)
    home = directory / "codex"
    home.mkdir(parents=True, exist_ok=False)
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.CreateJobObjectW.argtypes = [wintypes.LPVOID, wintypes.LPCWSTR]
    kernel.CreateJobObjectW.restype = wintypes.HANDLE
    kernel.AssignProcessToJobObject.argtypes = [wintypes.HANDLE, wintypes.HANDLE]
    kernel.QueryInformationJobObject.argtypes = [wintypes.HANDLE, ctypes.c_int, wintypes.LPVOID,
                                                wintypes.DWORD, ctypes.POINTER(wintypes.DWORD)]
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    group = kernel.CreateJobObjectW(None, None)
    if not group:
        raise ctypes.WinError(ctypes.get_last_error())
    # No SetInformationJobObject: no kill-on-close, quotas, priorities, or
    # explicit breakaway policy. Membership feasibility is all this tests.
    env = dict(os.environ, CODEX_HOME=str(home), CODEX_SQLITE_HOME=str(home / "sqlite"))
    core = subprocess.Popen([str(args.core.resolve()), "app-server"], stdin=subprocess.PIPE,
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, cwd=directory, env=env)
    messages = queue.Queue()
    def read():
        for line in core.stdout:
            try:
                messages.put(json.loads(line))
            except ValueError:
                messages.put({"malformed": True})
        messages.put(None)
    def drain():
        while core.stderr.read(4096):
            pass
    threading.Thread(target=read, daemon=True).start()
    threading.Thread(target=drain, daemon=True).start()

    observed_members = set()
    def rpc(identity, method, parameters):
        core.stdin.write((json.dumps({"id": identity, "method": method, "params": parameters}) + "\n").encode())
        core.stdin.flush()
        deadline = time.monotonic() + 25
        while time.monotonic() < deadline:
            observed_members.update(members())
            try:
                reply = messages.get(timeout=min(0.05, max(0.001, deadline-time.monotonic())))
            except queue.Empty:
                continue
            if reply is None or reply.get("malformed"):
                raise RuntimeError("Native diagnostic stream closed or changed format")
            if reply.get("id") == identity:
                return reply
        raise TimeoutError("Native diagnostic request expired")

    def members():
        buffer = ctypes.create_string_buffer(65536)
        returned = wintypes.DWORD()
        if not kernel.QueryInformationJobObject(group, 3, buffer, len(buffer), ctypes.byref(returned)):
            raise ctypes.WinError(ctypes.get_last_error())
        count = ctypes.c_uint32.from_buffer(buffer, 4).value
        if count > (len(buffer)-8)//ctypes.sizeof(ctypes.c_size_t):
            raise ValueError("Invalid native membership count")
        return [ctypes.c_size_t.from_buffer(buffer, 8+i*ctypes.sizeof(ctypes.c_size_t)).value for i in range(count)]

    try:
        if not kernel.AssignProcessToJobObject(group, wintypes.HANDLE(int(core._handle))):
            raise ctypes.WinError(ctypes.get_last_error())
        initial = members()
        initialized = rpc(1, "initialize", {"clientInfo": {"name": "codex_dock_native_containment", "version": "0.1"}})
        if "error" in initialized:
            raise RuntimeError("Native diagnostic initialization failed")
        core.stdin.write(b'{"method":"initialized","params":{}}\n')
        core.stdin.flush()
        observations = []
        # This is the entire command, executed by the real core. The inspector
        # is passive; it neither enrolls itself nor creates a custom wrapper.
        inspector_path = "'" + str(args.inspector.resolve()).replace("'", "''") + "'"
        script = "& " + inspector_path + " --inspect; & " + inspector_path + " --probe-descendant 3000"
        for identity, policy in [(2, "dangerFullAccess"), (3, "workspaceWrite")]:
            observed_members.clear()
            response = rpc(identity, "command/exec", {"command": [str(args.powershell.resolve()), "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script],
                           "cwd": str(directory), "sandboxPolicy": {"type": policy}, "timeoutMs": 15000, "outputBytesCap": 8192})
            result = response.get("result", {})
            inspector = None
            for line in result.get("stdout", "").splitlines():
                try:
                    candidate = json.loads(line)
                    if isinstance(candidate, dict) and "appContainer" in candidate:
                        inspector = candidate
                except ValueError:
                    pass
            # Keep structural result and sandbox evidence, never arbitrary
            # native diagnostics or command output in the evidence summary.
            observations.append({"policy": policy, "nativeErrorCode": response.get("error", {}).get("code"),
                                 "exitCode": result.get("exitCode"), "inspector": inspector,
                                 "observedNativeMembers": sorted(observed_members),
                                 "inspectorObservedInPassiveGroup": inspector is not None and inspector.get("probePid") in observed_members,
                                 "stderrPresent": bool(result.get("stderr"))})
        summary = {"passiveGroupAssigned": True, "initialMembers": initial,
                   "membershipBeforeNativeExit": members(), "observations": observations,
                   "desktopAttachmentQualified": False, "atomicStartupCoverageQualified": False,
                   "descendantCompletionQualified": False, "handoffQualified": False}
    finally:
        try:
            try:
                core.stdin.close()
            except BrokenPipeError:
                pass
            try:
                core.wait(timeout=10)
            except subprocess.TimeoutExpired:
                print(json.dumps({"ownedDiagnosticStillRunning": True, "corePid": core.pid}))
                raise
        finally:
            kernel.CloseHandle(group)  # No kill policy; native work is not terminated.
    summary["nativeCoreExitCode"] = core.returncode
    with (directory / "summary.json").open("x", encoding="utf-8") as file:
        json.dump(summary, file, indent=2)
    print(json.dumps(dict(summary, evidenceDirectory=str(directory))))


if __name__ == "__main__":
    main()
