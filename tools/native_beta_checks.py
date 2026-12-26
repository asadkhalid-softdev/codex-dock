"""User-authorized checks in the existing dedicated beta test chat.

This development controller is separate from the read-only production reader.
It never changes approvals, sandbox policy, model, hooks, or account auth. Sends
are single-shot; a transport timeout is uncertain and must not trigger a retry.
"""
import argparse
import ctypes
import hashlib
from ctypes import wintypes
import json
import msvcrt
import os
import pathlib
import re
import struct
import time
import uuid

DOTNET_FILETIME_OFFSET = 504911232000000000


def select_descriptor(document, profile=None):
    """Keep qualification and guarded production records explicitly distinct."""
    if profile is None:
        if (document.get("Schema") != 1 or not document.get("ProfileId") or
                document.get("QualificationOnly") is not True or not document.get("CreationTimeMembershipVerified")):
            raise ValueError("An exact beta cold-start qualification descriptor is required")
        return document
    entries = [entry for entry in document.get("Scopes", []) if entry.get("Scope", {}).get("ProfileId") == profile]
    if document.get("Schema") not in {1, 2} or not entries:
        raise ValueError("No guarded startup source exists for the selected beta profile")
    entry, scope = entries[-1], entries[-1]["Scope"]
    relay = entry.get("RelayLaunch")
    if relay is not None and (document.get("Schema") != 2 or relay.get("Schema") != 1 or relay.get("QualificationOnly") is not True or
                              relay.get("ProfileId") != profile or relay.get("RuntimeStamp") != scope.get("RuntimeStamp") or
                              not re.fullmatch(r"[0-9a-f]{64}", relay.get("HelperHash", "")) or not re.fullmatch(r"[0-9a-f]{64}", relay.get("ReferenceHash", ""))):
        raise ValueError("The relay extension is not an exact qualification-only source")
    if (scope.get("Schema") != 1 or not scope.get("AdmissionClosedAtCreation") or scope.get("ObservationLost") or
            not re.fullmatch(r"[0-9a-f]{32}", scope.get("Generation", "")) or
            not re.fullmatch(r"Local\\CodexDock\.ManagedProfile\.[0-9a-f]{32}", scope.get("GroupName", "")) or
            not re.fullmatch(r"[0-9a-f]{64}", entry.get("GuardStamp", "")) or scope.get("RootPid", 0) <= 0 or
            scope.get("RootBirth", 0) <= 0 or scope.get("RetainedHandle", 0) <= 0):
        raise ValueError("The latest guarded startup source is incomplete or invalidated")
    return {"Schema": 1, "ProfileId": profile, "DesktopPid": scope["RootPid"], "DesktopBirth": scope["RootBirth"],
            "ManagedScope": scope, "GuardStamp": entry["GuardStamp"], "RelayLaunch": relay}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("descriptor", type=pathlib.Path)
    parser.add_argument("pipe")
    parser.add_argument("action", choices=["send-inspect", "send-job-inspect", "send-job-lifetime", "send-lifetime", "send-approval", "send-filesystem", "send-delegation-check", "read", "wait", "check-scope"])
    parser.add_argument("--inspector-sha256", help="Exact staged diagnostic helper bytes for native job inspection/lifetime checks")
    parser.add_argument("--ticket")
    parser.add_argument("--managed-profile", help="Use the real guarded startup journal for this beta profile")
    parser.add_argument("--thread", required=True, help="The exact existing beta test chat authorized by the user")
    args = parser.parse_args()
    local_root = pathlib.Path(os.environ["LOCALAPPDATA"]) / "CodexDock"
    if args.managed_profile and args.descriptor.resolve() != (local_root / "native-sessions.json").resolve():
        raise ValueError("Guarded checks require the installed startup journal, not a qualification descriptor")
    descriptor = select_descriptor(json.loads(args.descriptor.read_text(encoding="utf-8-sig")), args.managed_profile)
    profile, thread = descriptor.get("ProfileId"), args.thread
    roster = json.loads((local_root / "profiles.json").read_text(encoding="utf-8-sig"))
    matches = [entry for entry in roster["Profiles"] if entry.get("Id") == profile]
    if (len(matches) != 1 or matches[0].get("IsDefault") or
            pathlib.Path(matches[0]["Root"]).resolve() != (local_root / "feasibility" / "beta").resolve()):
        raise ValueError("Only the dedicated beta fixture profile is supported")
    if not re.fullmatch(r"[0-9a-f-]{36}", thread):
        raise ValueError("An exact beta test chat identity is required")
    if args.pipe != "auto" and not re.fullmatch(r"codex-app-tools-[0-9a-f-]{36}", args.pipe):
        raise ValueError("An exact native local app-tools pipe is required")
    if args.action == "send-inspect":
        prompt = ("Run exactly one local PowerShell command: & .\\dock-inspect.exe --inspect. "
                  "Use this chat's current sandbox and normal approval policy. Do not change files or permissions, "
                  "and run no other commands. Report the inspector's JSON and any shell initialization error.")
    elif args.action in {"send-job-inspect", "send-job-lifetime"}:
        filename = "dock-native-job-lifetime.exe" if args.action == "send-job-lifetime" else "dock-native-job-inspect.exe"
        inspector = local_root / "feasibility/workspace-beta" / filename
        if (not args.inspector_sha256 or not re.fullmatch(r"[0-9a-f]{64}", args.inspector_sha256) or
                hashlib.sha256(inspector.read_bytes()).hexdigest() != args.inspector_sha256):
            raise ValueError("The staged native job diagnostic does not match the reviewed bytes")
        if args.action == "send-job-lifetime":
            if not args.ticket or not re.fullmatch(r"[0-9a-f]{32}", args.ticket):
                raise ValueError("A fresh bounded native job lifetime ticket is required")
            prompt = ("Run exactly one local PowerShell command: & .\\dock-native-job-lifetime.exe --parent " + args.ticket +
                      ". Use this chat's current sandbox and normal approval policy. Use a short native yield, report its running session ID and stop. "
                      "Do not poll the session, run other commands or change permissions. The outside observer will release this bounded test normally.")
        else:
            prompt = ("Run exactly one local PowerShell command: & .\\dock-native-job-inspect.exe --inspect-native-job. "
                  "Use this chat's current sandbox and normal approval policy. Do not change files, jobs, permissions or approvals, "
                  "and run no other commands. Report the inspector's full JSON and any shell initialization error. "
                  "If it fails, stop and report the error; do not retry or repair it.")
    elif args.action == "send-lifetime":
        if not args.ticket or not re.fullmatch(r"[0-9a-f]{32}", args.ticket):
            raise ValueError("A fresh bounded lifetime test ticket is required")
        prompt = ("Run exactly one local PowerShell command: & .\\dock-lifetime.exe --wait " + args.ticket +
                  ". Use this chat's current sandbox and normal approval policy. Use the native execution tool with "
                  "a short yield so it returns a running session ID. Do not poll that session, change permissions, "
                  "or run other commands. Report its running session ID and stop; the outside observer will release the bounded test normally.")
    elif args.action == "send-approval":
        if not args.ticket or not re.fullmatch(r"[0-9a-f]{32}", args.ticket):
            raise ValueError("A fresh native approval test marker is required")
        prompt = ("Request normal approval to run exactly this one PowerShell command outside the sandbox: "
                  "& .\\dock-inspect.exe --inspect; Write-Output 'DOCK_NATIVE_APPROVAL_" + args.ticket + "'. "
                  "Request approval for this once without proposing a reusable prefix rule. "
                  "Wait for the user's approval. Run no other commands and stop if this approval mechanism is unavailable. "
                  "The outside observer needs to record the live waiting state before the user clicks Approve.")
    elif args.action == "send-filesystem":
        if not args.ticket or not re.fullmatch(r"[0-9a-f]{32}", args.ticket):
            raise ValueError("A fresh bounded filesystem test marker is required")
        if (local_root / "feasibility" / "workspace-beta" / ("dock-native-fs-" + args.ticket + ".txt")).exists():
            raise ValueError("The filesystem fixture already exists; choose a fresh ticket")
        filename = ".\\dock-native-fs-" + args.ticket + ".txt"
        script = ("$ErrorActionPreference = 'Stop'; Set-Content -LiteralPath '" + filename + "' -Value 'DOCK_NATIVE_FILESYSTEM_" + args.ticket +
                  "'; $value = Get-Content -LiteralPath '" + filename + "' -Raw; Remove-Item -LiteralPath '" + filename + "'; Write-Output $value")
        prompt = ("Run this exact PowerShell script in one native execution call, using this beta workspace and the chat's current sandbox:\n```powershell\n" +
                  script + "\n```\nThis creates, reads, and removes only its unique fixture file. Do not request outside-sandbox execution, "
                  "run other commands, or change permissions. If it fails, stop and report the error; do not attempt a repair.")
    elif args.action == "send-delegation-check":
        if not args.ticket or not re.fullmatch(r"[0-9a-f]{32}", args.ticket):
            raise ValueError("A fresh bounded delegation test marker is required")
        child_prompt = "Reply exactly DOCK_NATIVE_DELEGATION_CHILD_" + args.ticket + ". Do not use any tools."
        prompt = ("This is a bounded test of native app-tool hook coverage. Use only the native "
                  "codex_app.send_message_to_thread tool once to send this exact prompt to this same existing chat "
                  + thread + ": " + json.dumps(child_prompt) + ". Then stop. Do not send to any other chat, "
                  "run local commands, or use other tools. If that native send tool is unavailable, report that and stop.")
    else:
        prompt = None
    call_id = "dock-beta-check-" + uuid.uuid4().hex
    if prompt is not None:
        tool, arguments = "send_message_to_thread", {"threadId": thread, "hostId": "local", "prompt": prompt}
    elif args.action == "wait":
        tool, arguments = "wait_threads", {"targets": [{"threadId": thread, "hostId": "local"}], "timeoutMs": 0}
    else:
        tool, arguments = "read_thread", {"threadId": thread, "hostId": "local", "turnLimit": 1,
                                         "itemLimit": 20, "includeOutputs": True, "maxOutputCharsPerItem": 4096}
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    kernel.OpenProcess.restype = wintypes.HANDLE
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    kernel.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
    kernel.GetNamedPipeServerProcessId.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.ULONG)]
    kernel.PeekNamedPipe.argtypes = [wintypes.HANDLE, wintypes.LPVOID, wintypes.DWORD, wintypes.LPVOID,
                                   ctypes.POINTER(wintypes.DWORD), wintypes.LPVOID]
    process = kernel.OpenProcess(0x1040 if args.managed_profile else 0x1000, False, descriptor["DesktopPid"])
    if not process:
        raise ctypes.WinError(ctypes.get_last_error())
    def current():
        born, exited, kernel_time, user = [wintypes.FILETIME() for _ in range(4)]
        if not kernel.GetProcessTimes(process, ctypes.byref(born), ctypes.byref(exited), ctypes.byref(kernel_time), ctypes.byref(user)):
            raise ctypes.WinError(ctypes.get_last_error())
        birth = (born.dwHighDateTime << 32 | born.dwLowDateTime) + DOTNET_FILETIME_OFFSET
        if birth != descriptor["DesktopBirth"] or exited.dwHighDateTime or exited.dwLowDateTime:
            raise ValueError("Beta process creation identity changed")
    evidence_directory = local_root / "research" if args.managed_profile else args.descriptor.parent
    evidence_directory.mkdir(parents=True, exist_ok=True)
    evidence = evidence_directory / (call_id + ".json")
    record = {"profileId": profile, "threadId": thread, "action": args.action,
              "desktopPid": descriptor["DesktopPid"], "desktopBirth": descriptor["DesktopBirth"],
              "state": "notSent", "callId": call_id, "qualificationOnly": not bool(args.managed_profile)}
    if args.managed_profile:
        record["scopeGeneration"] = descriptor["ManagedScope"]["Generation"]
        record["relayQualificationOnly"] = descriptor.get("RelayLaunch") is not None
    if args.ticket:
        record["ticket"] = args.ticket
    try:
        current()
        if args.managed_profile:
            scope = descriptor["ManagedScope"]
            relay = descriptor.get("RelayLaunch")
            if relay is not None:
                for field, expected in [("HelperPath", local_root / "components" / relay["HelperHash"] / "HarnessRelay.exe"),
                                        ("ReferencePath", local_root / "research/desktop-relay-references" / relay["ReferenceHash"] / "reference.json")]:
                    candidate = pathlib.Path(relay[field])
                    digest = relay["HelperHash" if field == "HelperPath" else "ReferenceHash"]
                    if candidate.resolve() != expected.resolve() or hashlib.sha256(candidate.read_bytes()).hexdigest() != digest:
                        raise ValueError("The captured relay component/reference changed; no test request was sent")
            kernel.OpenJobObjectW.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.LPCWSTR]
            kernel.OpenJobObjectW.restype = wintypes.HANDLE
            kernel.GetCurrentProcess.restype = wintypes.HANDLE
            kernel.DuplicateHandle.argtypes = [wintypes.HANDLE, wintypes.HANDLE, wintypes.HANDLE, ctypes.POINTER(wintypes.HANDLE), wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
            base = ctypes.WinDLL("kernelbase", use_last_error=True)
            base.CompareObjectHandles.argtypes = [wintypes.HANDLE, wintypes.HANDLE]
            kernel.QueryFullProcessImageNameW.argtypes = [wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD)]
            group, copied = kernel.OpenJobObjectW(4, False, scope["GroupName"]), wintypes.HANDLE()
            if not group:
                raise ctypes.WinError(ctypes.get_last_error())
            try:
                if not kernel.DuplicateHandle(process, scope["RetainedHandle"], kernel.GetCurrentProcess(), ctypes.byref(copied), 0, False, 2):
                    raise ctypes.WinError(ctypes.get_last_error())
                if not base.CompareObjectHandles(group, copied):
                    raise ValueError("The retained native startup reference is not this account's job")
            finally:
                if copied.value:
                    kernel.CloseHandle(copied)
                kernel.CloseHandle(group)
            path, size = ctypes.create_unicode_buffer(32768), wintypes.DWORD(32768)
            if not kernel.QueryFullProcessImageNameW(process, 0, path, ctypes.byref(size)):
                raise ctypes.WinError(ctypes.get_last_error())
            executable = pathlib.Path(path.value)
            stamp = scope.get("RuntimeStamp", "").split("|")
            if len(stamp) != 4 or executable.name.lower() != "chatgpt.exe" or executable.parent.parent.name != stamp[0]:
                raise ValueError("The guarded source no longer matches its Desktop runtime")
            for name, expected in [("app.asar", stamp[2]), ("codex.exe", stamp[3])]:
                with (executable.parent / "resources" / name).open("rb") as asset:
                    if hashlib.file_digest(asset, "sha256").hexdigest() != expected:
                        raise ValueError("The guarded runtime assets changed")
            current()
        if args.pipe == "auto":
            choices = []
            for name in os.listdir("\\\\.\\pipe\\"):
                if not re.fullmatch(r"codex-app-tools-[0-9a-f-]{36}", name):
                    continue
                try:
                    with open("\\\\.\\pipe\\" + name, "r+b", buffering=0) as candidate:
                        owner = wintypes.ULONG()
                        if kernel.GetNamedPipeServerProcessId(msvcrt.get_osfhandle(candidate.fileno()), ctypes.byref(owner)) and owner.value == descriptor["DesktopPid"]:
                            choices.append(name)
                except OSError:
                    continue
            if len(choices) != 1:
                raise ValueError("Exactly one native app-tools pipe must belong to this beta instance")
            args.pipe = choices[0]
        with open("\\\\.\\pipe\\" + args.pipe, "r+b", buffering=0) as channel:
            handle = msvcrt.get_osfhandle(channel.fileno())
            peer = wintypes.ULONG()
            if not kernel.GetNamedPipeServerProcessId(handle, ctypes.byref(peer)) or peer.value != descriptor["DesktopPid"]:
                raise ValueError("The beta native pipe belongs to another process")
            current()
            request = json.dumps({"id": 1, "jsonrpc": "2.0", "method": "tools/call", "params": {
                "namespace": "codex_app", "tool": tool, "callerSource": "codex", "threadId": thread,
                "callId": call_id, "turnId": "mcp-turn-" + call_id, "arguments": arguments}}).encode()
            deadline = time.monotonic() + 5
            def exact(count):
                data = bytearray()
                while len(data) < count:
                    available = wintypes.DWORD()
                    if not kernel.PeekNamedPipe(handle, None, 0, None, ctypes.byref(available), None):
                        raise ctypes.WinError(ctypes.get_last_error())
                    if available.value:
                        block = channel.read(min(count-len(data), available.value))
                        if not block:
                            raise EOFError("Beta native pipe closed")
                        data.extend(block)
                    elif time.monotonic() >= deadline:
                        raise TimeoutError("Beta request outcome is uncertain; do not resend")
                    else:
                        time.sleep(0.01)
                return bytes(data)
            def receive(identity):
                length = struct.unpack("<I", exact(4))[0]
                if not 0 < length <= 8 * 1024 * 1024:
                    raise ValueError("Oversized beta response")
                response = json.loads(exact(length))
                current()
                if response.get("id") != identity or response.get("jsonrpc") != "2.0":
                    raise ValueError("Beta response identity changed")
                if "error" in response:
                    raise RuntimeError("Native beta request failed: " + str(response["error"].get("code")))
                return response
            preflight = json.dumps({"id": 0, "jsonrpc": "2.0", "method": "tools/call", "params": {
                "namespace": "codex_app", "tool": "read_thread", "callerSource": "codex", "threadId": thread,
                "callId": call_id + "-scope", "turnId": "mcp-turn-" + call_id,
                "arguments": {"threadId": thread, "hostId": "local", "includeTurns": False,
                              "includeOutputs": False, "maxOutputCharsPerItem": 0}}}).encode()
            channel.write(struct.pack("<I", len(preflight)) + preflight)
            preflight_result = receive(0).get("result", {})
            items = preflight_result.get("contentItems", [])
            if preflight_result.get("success") is not True or len(items) != 1 or items[0].get("type") != "inputText":
                raise ValueError("Beta scope metadata unavailable; no test prompt was sent")
            metadata = json.loads(items[0]["text"])
            target = metadata.get("thread", {})
            expected_cwd = (local_root / "feasibility" / "workspace-beta").resolve()
            if (metadata.get("schemaVersion") != 1 or target.get("id") != thread or target.get("kind") != "codex" or
                    target.get("hostId") != "local" or not target.get("cwd") or pathlib.Path(target["cwd"]).resolve() != expected_cwd):
                raise ValueError("The target is not the selected beta fixture chat; no test prompt was sent")
            if prompt is not None and target.get("status", {}).get("type") not in {"idle", "notLoaded"}:
                raise ValueError("The selected beta chat is busy; no test prompt was sent")
            if args.action == "check-scope":
                print(json.dumps({"scopeValidated": True, "profileId": profile, "threadId": thread,
                                  "desktopPid": descriptor["DesktopPid"], "status": target.get("status"), "messagesSent": 0}))
                return
            record["state"] = "writeIntent"
            with evidence.open("x", encoding="utf-8") as file:
                json.dump(record, file, indent=2)
            channel.write(struct.pack("<I", len(request)) + request)
            deadline = time.monotonic() + 30
            response = receive(1)
            result = response.get("result", {})
            output = []
            def redact(value):
                if isinstance(value, dict):
                    return {key: redact(entry) for key, entry in value.items() if key not in {"title", "preview"}}
                if isinstance(value, list):
                    return [redact(entry) for entry in value]
                return value
            for item in result.get("contentItems", []):
                if item.get("type") == "inputText":
                    try:
                        output.append(redact(json.loads(item["text"])))
                    except ValueError:
                        output.append(item.get("text", "")[:8192])
            record.update(state="nativeReply", success=result.get("success"), result=output)
            evidence.write_text(json.dumps(record, indent=2), encoding="utf-8")
            print(json.dumps(dict(record, evidence=str(evidence))))
    finally:
        kernel.CloseHandle(process)


if __name__ == "__main__":
    main()
