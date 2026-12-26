"""Read only the native app-tools catalog from an explicitly selected local pipe.

No account tokens, process environments, chat contents, execution requests, or
approval decisions are read. Optional metadata reads use an explicitly selected
chat in that account as native request context. No messages are sent to it.
A required native authentication check is never bypassed.
"""
import argparse
import ctypes
from ctypes import wintypes
import json
import msvcrt
import re
import struct
import time


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("pipe")
    parser.add_argument("--read-thread")
    parser.add_argument("--context-thread")
    args = parser.parse_args()
    if not re.fullmatch(r"codex-app-tools-[0-9a-f-]{36}", args.pipe):
        raise ValueError("An exact native app-tools pipe name is required")
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.GetNamedPipeServerProcessId.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.ULONG)]
    kernel.PeekNamedPipe.argtypes = [wintypes.HANDLE, wintypes.LPVOID, wintypes.DWORD, wintypes.LPVOID,
                                   ctypes.POINTER(wintypes.DWORD), wintypes.LPVOID]
    with open("\\\\.\\pipe\\" + args.pipe, "r+b", buffering=0) as channel:
        handle = msvcrt.get_osfhandle(channel.fileno())
        peer = wintypes.ULONG()
        if not kernel.GetNamedPipeServerProcessId(handle, ctypes.byref(peer)):
            raise ctypes.WinError(ctypes.get_last_error())
        if args.read_thread:
            if not args.context_thread or not all(re.fullmatch(r"[0-9a-f-]{36}", value)
                                                 for value in [args.read_thread, args.context_thread]):
                raise ValueError("An exact target and a selected chat context in this account are required")
            method = "tools/call"
            parameters = {"namespace": "codex_app", "tool": "read_thread", "callerSource": "codex",
                          "threadId": args.context_thread, "callId": "dock-read-only-pipe-inspection",
                          "turnId": "mcp-turn-dock-read-only-pipe-inspection",
                          "arguments": {"threadId": args.read_thread, "hostId": "local",
                                        "includeTurns": False, "includeOutputs": False, "maxOutputCharsPerItem": 0}}
        else:
            method, parameters = "tools/list", {"threadStartKind": "all"}
        request = json.dumps({"id": 1, "jsonrpc": "2.0", "method": method, "params": parameters}).encode()
        channel.write(struct.pack("<I", len(request)) + request)
        deadline = time.monotonic() + 5

        def exact(count):
            result = bytearray()
            while len(result) < count:
                available = wintypes.DWORD()
                if not kernel.PeekNamedPipe(handle, None, 0, None, ctypes.byref(available), None):
                    raise ctypes.WinError(ctypes.get_last_error())
                if available.value:
                    block = channel.read(min(count-len(result), available.value))
                    if not block:
                        raise EOFError("Native pipe closed")
                    result.extend(block)
                elif time.monotonic() >= deadline:
                    raise TimeoutError("Native catalog deadline expired")
                else:
                    time.sleep(0.01)
            return bytes(result)

        size = struct.unpack("<I", exact(4))[0]
        if not 0 < size <= 8 * 1024 * 1024:
            raise ValueError("Native response exceeds the catalog bound")
        response = json.loads(exact(size))
        if "error" in response:
            print(json.dumps({"peerPid": peer.value, "catalogAvailable": False,
                              "nativeErrorCode": response["error"].get("code"),
                              "nativeError": str(response["error"].get("message", ""))[:500]}))
            return
        if args.read_thread:
            result = response.get("result", {})
            metadata = []
            for item in result.get("contentItems", []):
                if item.get("type") != "inputText":
                    continue
                try:
                    value = json.loads(item["text"])
                    # Preserve metadata only; even chat titles can contain a prompt.
                    def redact(value):
                        if isinstance(value, dict):
                            return {key: redact(entry) for key, entry in value.items()
                                    if key not in {"title", "name", "preview", "messages", "turns", "items", "text", "content"}}
                        if isinstance(value, list):
                            return [redact(entry) for entry in value]
                        return value
                    metadata.append(redact(value))
                except ValueError:
                    metadata.append({"nonJsonMetadata": True, "length": len(item.get("text", ""))})
            print(json.dumps({"peerPid": peer.value, "success": result.get("success"), "metadata": metadata}))
            return
        tools = response.get("result", {}).get("tools", [])
        selected = [{"name": tool["name"], "namespace": tool.get("namespace"),
                     "inputSchema": tool.get("inputSchema")}
                    for tool in tools if tool.get("name") in {"list_threads", "read_thread", "wait_threads", "send_message_to_thread"}]
        print(json.dumps({"peerPid": peer.value, "catalogAvailable": True,
                          "toolCount": len(tools), "toolNames": [tool.get("name") for tool in tools], "selectedTools": selected}))


if __name__ == "__main__":
    main()
