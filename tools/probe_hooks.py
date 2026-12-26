"""Read-only app-server hook diagnostics. Never trusts/enables a hook or starts a turn."""
import argparse
import json
import os
import pathlib
import queue
import subprocess
import threading
import time

p=argparse.ArgumentParser()
p.add_argument("exe")
p.add_argument("home",type=pathlib.Path)
p.add_argument("cwd",type=pathlib.Path)
p.add_argument("--standalone",action="store_true")
args=p.parse_args()
env=dict(os.environ,CODEX_HOME=str(args.home),CODEX_SQLITE_HOME=str(args.home/"sqlite"))
command=[args.exe,"app-server"]+([] if args.standalone else ["proxy"])
proc=subprocess.Popen(command,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True,encoding="utf-8",env=env)
messages=queue.Queue()
def read():
    for line in proc.stdout:
        try: messages.put(json.loads(line))
        except ValueError: pass
    messages.put(None)
threading.Thread(target=read,daemon=True).start()
errors=[]
def read_errors():
    for line in proc.stderr:
        if len(errors)<20: errors.append(line)
threading.Thread(target=read_errors,daemon=True).start()
def send(value):
    proc.stdin.write(json.dumps(value)+"\n")
    proc.stdin.flush()
try:
    send({"id":1,"method":"initialize","params":{"clientInfo":{"name":"codex_dock_diagnostic","version":"0.1"},"capabilities":{"experimentalApi":True}}})
    deadline=time.monotonic()+20
    received=set()
    while time.monotonic()<deadline:
        try: item=messages.get(timeout=1)
        except queue.Empty: continue
        if item is None: break
        if item.get("id")==1:
            if "error" in item: print(json.dumps({"initialize_error":item["error"].get("code")})); break
            send({"method":"initialized","params":{}})
            send({"id":2,"method":"hooks/list","params":{"cwds":[str(args.cwd)]}})
            send({"id":3,"method":"config/read","params":{"cwd":str(args.cwd),"includeLayers":False}})
        elif item.get("id")==2:
            received.add(2)
            if "error" in item: print(json.dumps({"hooks_error":item["error"].get("code")}))
            else:
                for entry in item.get("result",{}).get("data",[]):
                    print(json.dumps({"hooks":[{key:hook.get(key) for key in ("eventName","enabled","trustStatus","source","timeoutSec")} for hook in entry.get("hooks",[])],"errors":len(entry.get("errors",[])),"warnings":len(entry.get("warnings",[]))}))
        elif item.get("id")==3:
            received.add(3)
            if "error" in item: print(json.dumps({"config_error":item["error"].get("code")}))
            else:
                config=item.get("result",{}).get("config",{})
                print(json.dumps({"hooks_feature":config.get("features",{}).get("hooks")}))
        if received=={2,3}: break
    else: print(json.dumps({"diagnostic_timeout":True}))
finally:
    try: proc.stdin.close()
    except OSError: pass
    try: proc.wait(timeout=3)
    except subprocess.TimeoutExpired: proc.terminate(); proc.wait(timeout=3)
    if proc.returncode: print(json.dumps({"exit":proc.returncode,"stderr_present":bool(errors)}))
