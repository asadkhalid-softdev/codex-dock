"""Bounded inert ASAR inventory/search; recovered vendor code stays outside Git."""
import argparse
import json
import pathlib
import re
import struct

p = argparse.ArgumentParser()
p.add_argument("archive", type=pathlib.Path)
p.add_argument("--names", default=r"package\.json$|index\.html$|avatar|profile|account|\.css$")
p.add_argument("--search")
p.add_argument("--limit", type=int, default=30)
p.add_argument("--context", type=int, default=160)
p.add_argument("--export", type=pathlib.Path)
p.add_argument("--select")
args = p.parse_args()
with args.archive.open("rb") as source:
    header = source.read(16)
    tree = json.loads(source.read(struct.unpack_from("<I", header, 12)[0]))
    base = 8 + struct.unpack_from("<I", header, 4)[0]
    entries = []
    def walk(node, prefix=""):
        for name, metadata in node.get("files", {}).items():
            path = prefix + name
            if "files" in metadata:
                walk(metadata, path + "/")
            elif "offset" in metadata:
                entries.append((path, metadata))
    walk(tree)
    print(json.dumps({"files": len(entries), "matching_names": [path for path, _ in entries if re.search(args.names,path,re.I)][:args.limit]}))
    hits = 0
    for path, metadata in entries:
        if args.select and path != args.select:
            continue
        if not (args.search or args.export):
            continue
        if not path.endswith((".js", ".css", ".json", ".html")):
            continue
        source.seek(base + int(metadata["offset"]))
        data = source.read(metadata["size"])
        if args.export and args.select:
            args.export.parent.mkdir(parents=True, exist_ok=True)
            args.export.write_bytes(data)
        if not args.search:
            continue
        text = data.decode("utf-8", errors="replace")
        for m in re.finditer(args.search, text, re.I):
            print(json.dumps({"path":path,"offset":m.start(),"snippet":text[max(0,m.start()-args.context):m.end()+args.context]}))
            hits += 1
            if hits >= args.limit:
                break
        if hits >= args.limit:
            break
