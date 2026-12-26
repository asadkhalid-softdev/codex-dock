"""Bounded literal searches in locally recovered vendor code. Never executes it."""
import argparse
import json
from pathlib import Path

p = argparse.ArgumentParser()
p.add_argument("root", type=Path)
p.add_argument("needles", nargs="+")
p.add_argument("--limit", type=int, default=3)
p.add_argument("--context", type=int, default=300)
a = p.parse_args()
for path in a.root.glob("*.js"):
    text = path.read_text(encoding="utf-8")
    for needle in a.needles:
        cursor = 0
        for _ in range(a.limit):
            found = text.find(needle, cursor)
            if found < 0:
                break
            print(json.dumps({"file":path.name,"offset":found,"needle":needle,"snippet":text[max(0,found-a.context):found+len(needle)+a.context]}))
            cursor = found + len(needle)
