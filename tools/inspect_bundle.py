"""Read an installed ASAR without executing or modifying its JavaScript.

Recovered files stay in a caller-selected private research directory.
Do not commit recovered vendor source to Codex Dock.
"""
import argparse
import hashlib
import json
import pathlib
import re
import struct

parser = argparse.ArgumentParser()
parser.add_argument("archive", type=pathlib.Path)
parser.add_argument("--output", type=pathlib.Path, required=True)
parser.add_argument("--pattern", default=r"requestSingleInstanceLock|setPath\(|CODEX_HOME|credential|windows-account|user-data-dir")
args = parser.parse_args()
args.output.mkdir(parents=True, exist_ok=True)
with args.archive.open("rb") as source:
    header = source.read(16)
    tree = json.loads(source.read(struct.unpack_from("<I", header, 12)[0]))
    base = 8 + struct.unpack_from("<I", header, 4)[0]
    files = tree["files"][".vite"]["files"]["build"]["files"]
    matches = []
    for name, metadata in files.items():
        if not name.endswith(".js") or "offset" not in metadata:
            continue
        source.seek(base + int(metadata["offset"]))
        data = source.read(metadata["size"])
        text = data.decode("utf-8")
        (args.output / name).write_bytes(data)
        hits = list(re.finditer(args.pattern, text, re.IGNORECASE))
        if hits:
            matches.append({"path": ".vite/build/" + name,
                            "sha256": hashlib.sha256(data).hexdigest(),
                            "matches": len(hits),
                            "snippets": [text[max(0, m.start()-100):min(m.end()+200, m.start()+400)] for m in hits[:6]]})
print(json.dumps(matches, ensure_ascii=False, indent=2))
