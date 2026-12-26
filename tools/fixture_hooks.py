"""Prepare/install/remove only this run's beta-fixture hooks. Never grants trust."""
import argparse
import copy
import hashlib
import json
import os
from pathlib import Path
import tempfile
import uuid

EVENTS = ("PreToolUse", "PermissionRequest", "PostToolUse", "SessionStart",
          "SessionEnd", "UserPromptSubmit", "SubagentStart", "SubagentStop",
          "Stop", "Interrupt")


def quote(value):
    if any(c in str(value) for c in "\0\r\n"):
        raise ValueError("Invalid fixture hook argument")
    return "'" + str(value).replace("'", "''") + "'"


def load_fixture(info_path, hooks_path):
    info_path, hooks_path = Path(info_path).resolve(), Path(hooks_path).resolve()
    info = json.loads(info_path.read_text(encoding="utf-8-sig"))
    registry = Path(info["registry"]).resolve()
    workspace = Path(info["workspace"]).resolve()
    executable = Path(info["hookExecutable"]).resolve()
    if (registry != info_path.parent or not registry.name.startswith("enrollment-fixture-")
            or workspace.name != "workspace-beta" or workspace.parent.name != "feasibility"
            or workspace.parent.parent.name != "CodexDock"):
        raise ValueError("Not a dedicated enrollment fixture")
    expected = workspace.parent / "beta" / "codex" / "hooks.json"
    if hooks_path != expected.resolve() or not workspace.is_dir() or not executable.is_file():
        raise ValueError("Only the existing beta fixture hook file is supported")
    profile = info["profileId"]
    if not isinstance(profile, str) or not profile.isalnum():
        raise ValueError("Invalid fixture profile ID")
    command = "& " + " ".join(quote(x) for x in
                              (executable, registry, profile, "--fixture", workspace))
    return info, command


def transform(document, command, remove=False):
    result = copy.deepcopy(document)
    if not isinstance(result, dict):
        raise ValueError("Hook configuration must be an object")
    hooks = result.setdefault("hooks", {})
    if not isinstance(hooks, dict):
        raise ValueError("Unsupported hooks configuration")
    changed = 0
    for event in EVENTS:
        groups = hooks.get(event, [])
        if not isinstance(groups, list):
            raise ValueError("Unsupported event configuration: " + event)
        handler = {"type": "command", "command": command,
                   "timeout": 3 if event in ("Interrupt", "SessionEnd") else 10,
                   "statusMessage": "Codex Dock enrollment fixture"}
        found = False
        kept = []
        for group in groups:
            if not isinstance(group, dict) or not isinstance(group.get("hooks"), list):
                raise ValueError("Unsupported matcher group: " + event)
            remaining = []
            for existing in group["hooks"]:
                if isinstance(existing, dict) and existing.get("command") == command:
                    if existing != handler:
                        raise ValueError("An existing fixture command has unexpected settings")
                    found = True
                    if remove:
                        changed += 1
                        continue
                remaining.append(existing)
            if remaining or not remove or any(key != "hooks" for key in group):
                saved = dict(group)
                saved["hooks"] = remaining
                kept.append(saved)
        if not remove and not found:
            kept.append({"hooks": [handler]})
            changed += 1
        if event in hooks or kept:
            hooks[event] = kept
    return result, changed


def replace_checked(path, before, content):
    path = Path(path)
    if path.read_bytes() != before:
        raise RuntimeError("Hook configuration changed; nothing was replaced")
    backup = path.with_name(path.name + ".dock-fixture-" + uuid.uuid4().hex + ".bak")
    with backup.open("xb") as stream:
        stream.write(before)
        stream.flush()
        os.fsync(stream.fileno())
    temp = None
    try:
        with tempfile.NamedTemporaryFile(dir=path.parent, prefix=path.name + ".", suffix=".tmp", delete=False) as stream:
            temp = Path(stream.name)
            stream.write(content)
            stream.flush()
            os.fsync(stream.fileno())
        if path.read_bytes() != before:
            raise RuntimeError("Hook configuration changed; nothing was replaced")
        os.replace(temp, path)
        temp = None
    finally:
        if temp is not None:
            temp.unlink(missing_ok=True)
    return backup


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("info", type=Path)
    parser.add_argument("hooks", type=Path)
    parser.add_argument("--install", action="store_true")
    parser.add_argument("--remove", action="store_true")
    args = parser.parse_args()
    if args.install and args.remove:
        parser.error("Choose either --install or --remove")
    info, command = load_fixture(args.info, args.hooks)
    before = args.hooks.read_bytes()
    after, changed = transform(json.loads(before.decode("utf-8-sig")), command, args.remove)
    content = (json.dumps(after, indent=2, ensure_ascii=False) + "\n").encode("utf-8")
    candidate = Path(info["registry"]) / ("hooks-removal.json" if args.remove else "hooks-candidate.json")
    candidate.write_bytes(content)
    backup = replace_checked(args.hooks, before, content) if changed and (args.install or args.remove) else None
    print(json.dumps({"changedHandlers": changed, "installed": bool(backup),
                      "candidate": str(candidate), "backup": str(backup) if backup else None,
                      "sha256": hashlib.sha256(content).hexdigest(), "trustGranted": False}))


if __name__ == "__main__":
    main()
