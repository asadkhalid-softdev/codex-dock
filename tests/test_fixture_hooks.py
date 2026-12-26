import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("fixture_hooks", Path(__file__).resolve().parents[1] / "tools" / "fixture_hooks.py")
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class FixtureHooksTests(unittest.TestCase):
    def setUp(self):
        self.original = {"description": "User configuration", "extension": {"keep": True},
                         "hooks": {"PreToolUse": [{"matcher": "Bash", "hooks": [{"type": "command", "command": "user-command", "timeout": 7}]}],
                                   "CustomEvent": [{"hooks": [{"type": "command", "command": "extension-command"}]}]}}
        self.command = "& 'fixture.exe' 'registry' 'profile' '--fixture' 'workspace'"

    def test_preserves_unrelated_definitions_and_extension_fields(self):
        updated, count = module.transform(self.original, self.command)
        self.assertEqual(count, 10)
        self.assertEqual(updated["description"], self.original["description"])
        self.assertEqual(updated["extension"], self.original["extension"])
        self.assertEqual(updated["hooks"]["PreToolUse"][0], self.original["hooks"]["PreToolUse"][0])
        self.assertEqual(updated["hooks"]["CustomEvent"], self.original["hooks"]["CustomEvent"])
        self.assertEqual(len(self.original["hooks"]["PreToolUse"]), 1)

    def test_idempotence_and_scoped_removal_after_another_edit(self):
        added, _ = module.transform(self.original, self.command)
        self.assertEqual(module.transform(added, self.command), (added, 0))
        added["hooks"]["PreToolUse"].append({"hooks": [{"type": "command", "command": "another-user-hook"}]})
        removed, count = module.transform(added, self.command, remove=True)
        self.assertEqual(count, 10)
        self.assertEqual(removed["hooks"]["PreToolUse"][-1]["hooks"][0]["command"], "another-user-hook")
        self.assertEqual(removed["hooks"]["CustomEvent"], self.original["hooks"]["CustomEvent"])

    def test_unknown_schema_and_changed_own_definition_are_not_overwritten(self):
        with self.assertRaises(ValueError):
            module.transform({"hooks": {"Stop": "unknown"}}, self.command)
        added, _ = module.transform(self.original, self.command)
        added["hooks"]["Stop"][0]["hooks"][0]["timeout"] = 999
        with self.assertRaises(ValueError):
            module.transform(added, self.command)

    def test_removal_preserves_metadata_on_a_now_empty_group(self):
        added, _ = module.transform(self.original, self.command)
        added["hooks"]["Stop"][0]["extension"] = {"preserve": True}
        removed, _ = module.transform(added, self.command, remove=True)
        self.assertEqual(removed["hooks"]["Stop"], [{"hooks": [], "extension": {"preserve": True}}])

    def test_checked_replace_preserves_backup_and_refuses_concurrent_edits(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "hooks.json"
            path.write_bytes(b"old")
            backup = module.replace_checked(path, b"old", b"new")
            self.assertEqual(path.read_bytes(), b"new")
            self.assertEqual(backup.read_bytes(), b"old")
            with self.assertRaises(RuntimeError):
                module.replace_checked(path, b"old", b"discard other changes")
            self.assertEqual(path.read_bytes(), b"new")

    def test_fixture_scope_and_quoting(self):
        with tempfile.TemporaryDirectory() as folder:
            base = Path(folder) / "apostrophe ' ä" / "CodexDock" / "feasibility"
            workspace = base / "workspace-beta"
            workspace.mkdir(parents=True)
            hooks = base / "beta" / "codex" / "hooks.json"
            hooks.parent.mkdir(parents=True)
            hooks.write_text("{}", encoding="utf-8")
            registry = base / "enrollment-fixture-test"
            registry.mkdir()
            executable = registry / "DockHook.exe"
            executable.write_bytes(b"fixture")
            info = registry / "fixture-info.json"
            info.write_text(json.dumps({"registry": str(registry), "workspace": str(workspace), "hookExecutable": str(executable), "profileId": "fixture123"}), encoding="utf-8")
            _, command = module.load_fixture(info, hooks)
            self.assertIn("apostrophe '' ä", command)
            with self.assertRaises(ValueError):
                module.load_fixture(info, base / "default" / "hooks.json")


if __name__ == "__main__":
    unittest.main()
