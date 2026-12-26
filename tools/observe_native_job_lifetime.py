"""Bounded external observer; only queries processes and releases its beta fixture."""
import argparse
import ctypes
from ctypes import wintypes
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import time

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("ticket")
parser.add_argument("output", type=Path)
args = parser.parse_args()
if not re.fullmatch(r"[0-9a-f]{32}", args.ticket):
    raise ValueError("An exact fresh fixture ticket is required")
root = Path(os.environ["LOCALAPPDATA"]) / "CodexDock"
prefix = root / "feasibility/workspace-beta" / ("dock-native-job-" + args.ticket)
parent_release = Path(str(prefix) + ".parent-release")
child_release = Path(str(prefix) + ".child-release")
kernel = ctypes.WinDLL("kernel32", use_last_error=True)
kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
kernel.OpenProcess.restype = wintypes.HANDLE
kernel.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
kernel.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
kernel.GetExitCodeProcess.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)]
kernel.CloseHandle.argtypes = [wintypes.HANDLE]
handles = []
record = {"ticket": args.ticket, "diagnosticOnly": True, "nativeJobHandlesRetained": False}


def pin(pid, birth):
    handle = kernel.OpenProcess(0x101000, False, pid)
    if not handle:
        raise ctypes.WinError(ctypes.get_last_error())
    handles.append(handle)
    born, exited, kernel_time, user = [wintypes.FILETIME() for _ in range(4)]
    if not kernel.GetProcessTimes(handle, ctypes.byref(born), ctypes.byref(exited), ctypes.byref(kernel_time), ctypes.byref(user)):
        raise ctypes.WinError(ctypes.get_last_error())
    actual = (born.dwHighDateTime << 32 | born.dwLowDateTime) + 504911232000000000
    if actual != birth or exited.dwHighDateTime or exited.dwLowDateTime:
        raise ValueError("The fixture process creation identity changed or exited")
    return handle


try:
    deadline = time.monotonic() + 60
    parent_ready = Path(str(prefix) + ".parent-ready.json")
    child_ready = Path(str(prefix) + ".child-ready.json")
    while not (parent_ready.exists() and child_ready.exists()):
        if time.monotonic() >= deadline:
            raise TimeoutError("The exact beta fixture did not publish readiness; do not resend")
        time.sleep(0.05)
    parent = json.loads(parent_ready.read_text(encoding="utf-8-sig"))
    child = json.loads(child_ready.read_text(encoding="utf-8-sig"))
    if parent["ticket"] != args.ticket or child["ticket"] != args.ticket or parent["childPid"] != child["inspection"]["pid"] or parent["childBirth"] != child["inspection"]["birth"]:
        raise ValueError("The fixture's exact child identity did not match")
    parent_handle = pin(parent["inspection"]["pid"], parent["inspection"]["birth"])
    child_handle = pin(parent["childPid"], parent["childBirth"])
    record.update(parent=parent, child=child, processIdentitiesPinned=True)
    args.output.write_text(json.dumps(record, indent=2), encoding="utf-8")
    parent_release.write_text("release", encoding="ascii")
    if kernel.WaitForSingleObject(parent_handle, 5000) != 0:
        raise TimeoutError("The fixture parent did not exit after its normal release")
    parent_code = wintypes.DWORD()
    if not kernel.GetExitCodeProcess(parent_handle, ctypes.byref(parent_code)):
        raise ctypes.WinError(ctypes.get_last_error())
    record["parentExitCode"] = parent_code.value
    record["childAliveAfterParentExit"] = kernel.WaitForSingleObject(child_handle, 0) == 258
    record["childAliveThreeSecondsLater"] = kernel.WaitForSingleObject(child_handle, 3000) == 258
    command = [sys.executable, str(Path(__file__).with_name("native_beta_checks.py")), str(root / "native-sessions.json"), "auto", "read",
               "--managed-profile", "c98eeaed9c654beca13ae62b275ec55b", "--thread", "01a26019-7442-7d72-a7ff-a1bf89cdc2e1"]
    observed = subprocess.run(command, capture_output=True, text=True, timeout=10, check=True)
    record["nativeStateAfterParentExit"] = json.loads(observed.stdout)
    if kernel.WaitForSingleObject(child_handle, 0) == 258:
        child_release.write_text("release", encoding="ascii")
        record["childReleasedNormally"] = True
    else:
        record["childReleasedNormally"] = False
    if kernel.WaitForSingleObject(child_handle, 5000) != 0:
        raise TimeoutError("The fixture child did not exit within its bounded release window")
    child_code = wintypes.DWORD()
    if not kernel.GetExitCodeProcess(child_handle, ctypes.byref(child_code)):
        raise ctypes.WinError(ctypes.get_last_error())
    record["childExitCode"] = child_code.value
    record["normalChildMarkerExists"] = Path(str(prefix) + ".child-ended.json").exists()
    print(json.dumps({key: record[key] for key in ["ticket", "parentExitCode", "childAliveAfterParentExit", "childAliveThreeSecondsLater", "childReleasedNormally", "childExitCode", "normalChildMarkerExists"]}))
finally:
    # Release only this ticket's bounded helper loops, never terminate a process.
    if not parent_release.exists():
        parent_release.write_text("release", encoding="ascii")
    if not child_release.exists():
        child_release.write_text("release", encoding="ascii")
    for handle in handles:
        kernel.CloseHandle(handle)
    args.output.write_text(json.dumps(record, indent=2), encoding="utf-8")
