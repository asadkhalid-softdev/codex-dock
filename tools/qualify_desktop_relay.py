"""Read-only qualification of the Desktop bootstrap adapter, without selecting
it in either Desktop window. Sends initialize, thread/loaded/list and optionally
thread/read to an owned private core process. This cannot prove Desktop stream propagation,
native sandbox behavior, approvals, descendants, or handoff readiness.
"""
import argparse
import ctypes
from ctypes import wintypes
import hashlib
import json
import os
from pathlib import Path
import queue
import subprocess
import struct
import threading
import time
import uuid

import psutil


def policy_shape(value):
    return (isinstance(value, dict) and isinstance(value.get("appServerVersion"), str) and
            isinstance(value.get("configRequirements"), dict) and "requirements" in value["configRequirements"])


def read_policy_rpc(command, environment):
    """The native startup helper has a separate protocol, with no initialize."""
    process = subprocess.Popen(command, env=environment, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                               stderr=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW)
    replies = queue.Queue()

    def receive():
        try:
            while True:
                line = process.stdout.readline(4 * 1024 * 1024 + 1)
                if not line or len(line) > 4 * 1024 * 1024:
                    raise ValueError("Native startup policy reply unavailable or excessive")
                replies.put(json.loads(line))
        except Exception as error:
            replies.put(error)

    threading.Thread(target=receive, daemon=True).start()
    try:
        process.stdin.write(b'{"id":1,"method":"configRequirements/read","params":{}}\n')
        process.stdin.flush()
        deadline = time.monotonic() + 15
        for _ in range(256):
            reply = replies.get(timeout=max(0.001, deadline - time.monotonic()))
            if isinstance(reply, Exception):
                raise reply
            if "id" not in reply:
                continue
            value = reply.get("result")
            if (reply.get("id") != 1 or "method" in reply or "error" in reply or not isinstance(value, dict) or
                    not isinstance(value.get("appServerVersion"), str) or "requirements" not in value):
                raise ValueError("Native startup policy RPC did not return its required schema")
            break
        else:
            raise ValueError("Too many unrelated startup messages")
    finally:
        process.stdin.close()
        # A timeout is not terminal proof; the caller must inspect this exact
        # owned process rather than starting an automatic retry.
        try:
            code = process.wait(timeout=10)
        except subprocess.TimeoutExpired as error:
            raise RuntimeError("Owned startup-policy process still running: " + str(process.pid)) from error
    if code != 0:
        raise ValueError("Owned native startup helper failed")
    return code


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--notification-filters", type=Path, help="Reviewable JSON list of the pinned Desktop's notification exclusions")
    parser.add_argument("--read-thread", help="Read existing thread metadata/history without loading or starting a turn")
    options = parser.parse_args()
    filters = []
    if options.notification_filters:
        filters = json.loads(options.notification_filters.read_text(encoding="utf-8-sig"))
        if (not isinstance(filters, list) or len(filters) > 256 or
                any(not isinstance(value, str) or not value or len(value) > 128 for value in filters)):
            raise ValueError("Invalid bounded notification-filter qualification fixture")
    root = Path(os.environ["LOCALAPPDATA"]) / "CodexDock"
    beta = root / "feasibility/beta"
    roster = json.loads((root / "profiles.json").read_text(encoding="utf-8-sig"))
    profiles = [p for p in roster["Profiles"] if not p.get("IsDefault") and Path(p["Root"]).resolve() == beta.resolve()]
    if len(profiles) != 1:
        raise ValueError("Exactly the existing dedicated beta fixture is required")
    journal = json.loads((root / "native-sessions.json").read_text(encoding="utf-8-sig"))
    source = [e["Scope"] for e in journal["Scopes"] if e["Scope"]["ProfileId"] == profiles[0]["Id"]][-1]
    if source.get("ObservationLost") or not source.get("AdmissionClosedAtCreation"):
        raise ValueError("The source account's current startup identity is unavailable")

    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    kernel.OpenProcess.restype = wintypes.HANDLE
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    kernel.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
    handles = []

    def pin(pid):
        handle = kernel.OpenProcess(0x1000, False, pid)
        if not handle:
            raise ctypes.WinError(ctypes.get_last_error())
        handles.append(handle)
        fields = [wintypes.FILETIME() for _ in range(4)]
        if not kernel.GetProcessTimes(handle, *(ctypes.byref(v) for v in fields)):
            raise ctypes.WinError(ctypes.get_last_error())
        if fields[1].dwHighDateTime or fields[1].dwLowDateTime:
            raise ValueError("The selected process has exited")
        return (fields[0].dwHighDateTime << 32 | fields[0].dwLowDateTime) + 504911232000000000

    try:
        if pin(source["RootPid"]) != source["RootBirth"]:
            raise ValueError("The beta Desktop process changed")
        desktop = psutil.Process(source["RootPid"])
        # A provider may own another app-server below this account. Select the
        # Desktop primary launch shape, not an arbitrary matching executable.
        cores = [p for p in desktop.children(recursive=True) if p.name().lower() == "codex.exe" and
                 "app-server" in p.cmdline() and "--analytics-default-enabled" in p.cmdline()]
        if len(cores) != 1:
            raise ValueError("The existing beta core is unavailable or ambiguous")
        core = cores[0]
        core_birth = pin(core.pid)
        if desktop.pid not in [p.pid for p in core.parents()]:
            raise ValueError("The selected core no longer belongs to the beta Desktop tree")
        native = core.environ()
        inherited = core.parent().environ()
        home = beta / "codex"
        if Path(native["CODEX_HOME"]).resolve() != home.resolve():
            raise ValueError("The selected native core belongs to another home")
        core_path = Path(core.exe())
        expected_hash = source["RuntimeStamp"].split("|")[-1]
        if hashlib.sha256(core_path.read_bytes()).hexdigest() != expected_hash:
            raise ValueError("Native core bytes differ from the actual startup source")
        args = core.cmdline()[1:]
        split = args.index("--plugin-mcp-launch-cwd")
        relay = Path(__file__).resolve().parents[1] / "artifacts/desktop-relay-bootstrap/HarnessRelay.exe"
        if not relay.is_file():
            raise ValueError("Build the development relay candidate first")

        def bootstrap_environment(env):
            # Never serialize the entire environment, native binding, account
            # tokens, auth files or other unrelated process data.
            return {k: v for k, v in env.items() if k == "CODEX_MCP_NODE_PATH" or k == "GIT_CONFIG_COUNT" or k.startswith(("GIT_CONFIG_KEY_", "GIT_CONFIG_VALUE_"))}

        directory = root / "research" / ("desktop-relay-bootstrap-" + uuid.uuid4().hex)
        directory.mkdir()
        reference = directory / "reference.json"
        snapshot = directory / "snapshot.json"
        before = bootstrap_environment(inherited)
        # The pinned host sets this common bootstrap value before starting
        # either a native core or a generic override; the parent's earlier
        # bundled path is not the environment the relay will actually receive.
        if "CODEX_MCP_NODE_PATH" in native:
            before["CODEX_MCP_NODE_PATH"] = native["CODEX_MCP_NODE_PATH"]
        plan = {"Schema": 1, "QualificationOnly": True, "NativeCore": str(core_path), "NativeCoreHash": expected_hash,
                "FrontendArguments": args[:split], "NativeBootstrapArguments": args[split:],
                "InheritedEnvironment": before, "NativeEnvironment": bootstrap_environment(native)}
        reference.write_text(json.dumps(plan, indent=2), encoding="utf-8")
        environment = dict(inherited)
        environment.update(before)
        environment.update({"CODEX_HOME": str(home), "CODEX_SQLITE_HOME": str(home / "sqlite"),
                            "CODEX_CLI_PATH": str(relay), "CODEX_APP_RUNTIME_CLI_PATH": str(relay),
                            "PATH": inherited["PATH"] + ";" + str(relay.parent),
                            "CODEX_DOCK_DESKTOP_RELAY_REFERENCE": str(reference),
                            "CODEX_DOCK_DESKTOP_RELAY_SHA256": hashlib.sha256(reference.read_bytes()).hexdigest(),
                            "CODEX_DOCK_DESKTOP_RELAY_SNAPSHOT": str(snapshot)})
        for key in ["CODEX_MCP_PARENT_BINDING", "CODEX_MCP_PARENT_PID"]:
            if key in native:
                environment[key] = native[key]
            else:
                environment.pop(key, None)
        if pin(core.pid) != core_birth or pin(desktop.pid) != source["RootBirth"]:
            raise ValueError("The captured native source changed before qualification")

        version = subprocess.run([str(relay), "--version"], env=environment, capture_output=True, timeout=10,
                                 creationflags=subprocess.CREATE_NO_WINDOW, check=True)
        if not version.stdout or len(version.stdout) > 4096:
            raise ValueError("The auxiliary native version reply was not verified")

        asar = Path(desktop.exe()).parent / "resources/app.asar"
        with asar.open("rb") as file:
            _, header_size, _, size = struct.unpack("<4I", file.read(16))
            header = json.loads(file.read(size))
            member = header["files"]["package.json"]
            file.seek(8 + header_size + int(member["offset"]))
            app_version = json.loads(file.read(member["size"]))["version"]
        client = json.dumps({"name": "codex_desktop", "title": "Codex Desktop", "version": app_version}, separators=(",", ":"))
        prefix = args[:args.index("--analytics-default-enabled") + 1]
        policy_args = prefix + ["--print-startup-config", "--startup-client-info", client]
        policy = subprocess.run([str(relay), *policy_args], env=environment, capture_output=True, timeout=20,
                                creationflags=subprocess.CREATE_NO_WINDOW, check=True)
        if not policy_shape(json.loads(policy.stdout)):
            raise ValueError("Native startup policy output did not match Desktop's required schema")
        # Never invoke --startup-sign-out or any login/approval mutation.
        policy_rpc_code = read_policy_rpc([str(relay), *prefix, "--startup-oauth", "--startup-client-info", client], environment)

        process = subprocess.Popen([str(relay), *args[:split]], env=environment, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                   stderr=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW)
        replies = queue.Queue()

        def receive():
            try:
                while True:
                    line = process.stdout.readline(64 * 1024 * 1024 + 1)
                    if not line:
                        raise EOFError("Owned metadata connection closed")
                    if len(line) > 64 * 1024 * 1024:
                        raise ValueError("Oversized native metadata reply")
                    replies.put((json.loads(line), len(line)))
            except Exception as error:
                replies.put(error)

        threading.Thread(target=receive, daemon=True).start()

        def call(identifier, method, params):
            process.stdin.write((json.dumps({"id": identifier, "method": method, "params": params}) + "\n").encode())
            process.stdin.flush()
            deadline = time.monotonic() + 15
            for _ in range(256):
                received = replies.get(timeout=max(0.001, deadline - time.monotonic()))
                if isinstance(received, Exception):
                    raise received
                reply, record_bytes = received
                if "id" not in reply:
                    continue
                if reply["id"] != identifier or "error" in reply or not isinstance(reply.get("result"), dict):
                    raise ValueError("The owned native metadata request was not verified")
                return reply["result"], record_bytes
            raise ValueError("Excessive unrelated native messages")

        result = {"qualificationOnly": True, "desktopUnchanged": False, "modelsStarted": 0, "toolsExecuted": 0,
                  "desktopPropagationVerified": False, "sourceRootPid": desktop.pid, "sourceCorePid": core.pid,
                  "sourceRootBirth": source["RootBirth"], "sourceCoreBirth": core_birth, "privateRelayPid": process.pid,
                  "auxiliaryVersionExitCode": version.returncode, "startupPolicyExitCode": policy.returncode,
                  "startupPolicyRpcExitCode": policy_rpc_code}
        try:
            call(1, "initialize", {"clientInfo": {"name": "dock_bootstrap_metadata", "version": "0.1"},
                                  "capabilities": {"experimentalApi": True, "optOutNotificationMethods": filters}})
            process.stdin.write(b'{"method":"initialized","params":{}}\n')
            process.stdin.flush()
            loaded, _ = call(2, "thread/loaded/list", {})
            if loaded.get("data") != []:
                raise ValueError("An owned fresh server must not be mistaken for Desktop's loaded threads")
            result["notificationFilterCount"] = len(filters)
            if options.read_thread:
                history, record_bytes = call(3, "thread/read", {"threadId": options.read_thread, "includeTurns": True})
                thread = history.get("thread", {})
                if thread.get("id") != options.read_thread or not isinstance(thread.get("cwd"), str):
                    raise ValueError("The existing thread's native metadata was not verified")
                result.update(readOnlyThreadVerified=True, historyRecordBytes=record_bytes)
                del history, thread
            observed = subprocess.run([str(relay), "--observe", str(snapshot)], capture_output=True, timeout=5,
                                      creationflags=subprocess.CREATE_NO_WINDOW, check=True)
            observation = json.loads(observed.stdout)
            activity = observation.get("activity", {})
            if not activity.get("Initialized") or activity.get("ObservationLost") or activity.get("PendingClientRequests"):
                raise ValueError("The candidate lost metadata coverage during private qualification")
            if options.read_thread and not any(value.get("Id") == options.read_thread for value in activity.get("Threads", [])):
                raise ValueError("The candidate did not project the existing thread's metadata")
            result.update(initialized=True, privateLoadedThreads=0, observation=observation)
        finally:
            process.stdin.close()
            try:
                result["privateExitCode"] = process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                result["privateProcessStillRunning"] = True
                (directory / "result.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
                raise RuntimeError("The exact owned metadata process remains live; inspect its recorded PID before any retry")
        result["desktopUnchanged"] = pin(desktop.pid) == source["RootBirth"] and pin(core.pid) == core_birth
        (directory / "result.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
        print(json.dumps({"evidence": str(directory / "result.json"), **result}))
    finally:
        for handle in handles:
            kernel.CloseHandle(handle)


if __name__ == "__main__":
    main()
