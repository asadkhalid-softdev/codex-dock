"""Read-only transport qualification, using a fresh diagnostic home.

No model turn, command, approval, Desktop launch, or account-profile mutation.
The resulting endpoint is explicitly qualification-only, never an idle proof.
"""
import argparse
import json
import os
import pathlib
import queue
import struct
import subprocess
import threading
import time
import uuid


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("relay", type=pathlib.Path)
    parser.add_argument("core", type=pathlib.Path)
    parser.add_argument("output_root", type=pathlib.Path)
    args = parser.parse_args()
    directory = args.output_root.resolve() / ("harness-relay-qualification-" + uuid.uuid4().hex)
    directory.mkdir(parents=True, exist_ok=False)
    home = directory / "codex"
    home.mkdir()
    endpoint_file = directory / "endpoint.json"
    env = dict(os.environ, CODEX_HOME=str(home), CODEX_SQLITE_HOME=str(home / "sqlite"))
    process = subprocess.Popen([str(args.relay.resolve()), "--core", str(args.core.resolve()), "--snapshot", str(endpoint_file), "--", "app-server"],
                               stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env)
    messages = queue.Queue()

    def read():
        for line in process.stdout:
            try:
                messages.put(json.loads(line))
            except ValueError:
                messages.put({"malformed": True})
        messages.put(None)

    threading.Thread(target=read, daemon=True).start()
    # Drain diagnostics without retaining account, command, or output contents.
    def drain_errors():
        while process.stderr.read(4096):
            pass
    threading.Thread(target=drain_errors, daemon=True).start()

    def send(value):
        process.stdin.write((json.dumps(value) + "\n").encode())
        process.stdin.flush()

    def result(identity):
        deadline = time.monotonic() + 15
        while time.monotonic() < deadline:
            message = messages.get(timeout=max(0.1, deadline - time.monotonic()))
            if message is None or message.get("malformed"):
                raise RuntimeError("Native transport closed or changed format")
            if message.get("id") == identity:
                if "error" in message:
                    raise RuntimeError("Native read-only metadata request failed")
                return message["result"]
        raise TimeoutError("Native metadata deadline expired")

    def exact(stream, length):
        data = bytearray()
        while len(data) < length:
            block = stream.read(length - len(data))
            if not block:
                raise RuntimeError("Snapshot channel closed")
            data.extend(block)
        return bytes(data)

    try:
        send({"id": 1, "method": "initialize", "params": {"clientInfo": {"name": "codex_dock_relay_qualification", "version": "0.1"}}})
        result(1)
        send({"method": "initialized", "params": {}})
        send({"id": 2, "method": "thread/loaded/list", "params": {}})
        loaded = result(2)
        endpoint = json.loads(endpoint_file.read_text(encoding="utf-8-sig"))
        if not endpoint.get("QualificationOnly"):
            raise RuntimeError("Diagnostic endpoint is not marked qualification-only")
        deadline = time.monotonic() + 3
        while True:
            try:
                channel = open("\\\\.\\pipe\\LOCAL\\" + endpoint["Channel"], "r+b", buffering=0)
                break
            except OSError:
                if time.monotonic() >= deadline:
                    raise
                time.sleep(0.02)
        with channel:
            request = b'{"action":"snapshot"}'
            channel.write(struct.pack("<I", len(request)) + request)
            size = struct.unpack("<I", exact(channel, 4))[0]
            if not 0 < size <= 16 * 1024 * 1024:
                raise RuntimeError("Invalid snapshot size")
            snapshot = json.loads(exact(channel, size))
            channel.write(struct.pack("<I", 3) + b"ack")
        activity = snapshot["activity"]
        assert snapshot["generation"] == endpoint["Generation"]
        assert snapshot["qualificationOnly"] is True
        assert activity["Initialized"] and not activity["ObservationLost"] and not activity["CoreExited"]
        assert not activity["PendingClientRequests"] and not activity["ServerRequests"]
        summary = {"qualifiedTransport": True, "desktopAttachmentQualified": False, "qualificationOnly": True,
                   "loadedThreads": len(loaded["data"]), "initializedObserved": activity["Initialized"],
                   "observationLost": activity["ObservationLost"], "generationMatched": True,
                   "nativeExecutionRequests": 0, "nativeApprovalDecisions": 0}
        with (directory / "summary.json").open("x", encoding="utf-8") as file:
            json.dump(summary, file, indent=2)
        print(json.dumps(dict(summary, evidenceDirectory=str(directory))))
    finally:
        process.stdin.close()
        # This is an owned, empty diagnostic server. A timeout is reported;
        # it is not misrepresented as native completion or another launch.
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            print(json.dumps({"diagnosticStillRunning": True, "relayPid": process.pid}))
            raise
        if process.returncode:
            raise RuntimeError("Native diagnostic relay exited unsuccessfully")


if __name__ == "__main__":
    main()
