import importlib.util
from pathlib import Path
import unittest


spec = importlib.util.spec_from_file_location(
    "native_beta_checks", Path(__file__).resolve().parents[1] / "tools" / "native_beta_checks.py")
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class DescriptorTests(unittest.TestCase):
    def setUp(self):
        self.scope = {"Schema": 1, "ProfileId": "beta", "Generation": "a" * 32,
                      "GroupName": "Local\\CodexDock.ManagedProfile." + "b" * 32,
                      "RootPid": 123, "RootBirth": 456, "RetainedHandle": 789,
                      "AdmissionClosedAtCreation": True, "ObservationLost": False}
        self.journal = {"Schema": 1, "Scopes": [{"Scope": self.scope, "GuardStamp": "c" * 64}]}

    def test_qualification_and_managed_records_cannot_promote_each_other(self):
        with self.assertRaises(ValueError):
            module.select_descriptor(self.journal)
        qualification = {"Schema": 1, "ProfileId": "beta", "QualificationOnly": True,
                         "CreationTimeMembershipVerified": True}
        self.assertIs(module.select_descriptor(qualification), qualification)
        with self.assertRaises(ValueError):
            module.select_descriptor(qualification, "beta")

    def test_latest_unbound_startup_intent_prevents_fallback(self):
        self.journal["Scopes"].append({"Scope": dict(self.scope, RootPid=0), "GuardStamp": "c" * 64})
        with self.assertRaises(ValueError):
            module.select_descriptor(self.journal, "beta")

    def test_latest_invalidated_source_prevents_fallback(self):
        self.journal["Scopes"].append({"Scope": dict(self.scope, ObservationLost=True), "GuardStamp": "c" * 64})
        with self.assertRaises(ValueError):
            module.select_descriptor(self.journal, "beta")

    def test_missing_profile_cannot_use_another_account(self):
        with self.assertRaises(ValueError):
            module.select_descriptor(self.journal, "other")

    def test_bound_managed_identity_remains_distinct(self):
        result = module.select_descriptor(self.journal, "beta")
        self.assertEqual((result["DesktopPid"], result["DesktopBirth"]), (123, 456))
        self.assertNotIn("QualificationOnly", result)

    def test_relay_observation_stays_qualification_only(self):
        relay = {"Schema": 1, "QualificationOnly": True, "ProfileId": "beta", "RuntimeStamp": "fixture", "HelperHash": "d" * 64, "ReferenceHash": "e" * 64}
        self.scope["RuntimeStamp"] = "fixture"
        self.journal["Schema"] = 2
        self.journal["Scopes"][0]["RelayLaunch"] = relay
        self.assertTrue(module.select_descriptor(self.journal, "beta")["RelayLaunch"]["QualificationOnly"])
        relay["QualificationOnly"] = False
        with self.assertRaises(ValueError):
            module.select_descriptor(self.journal, "beta")

    def test_old_schema_cannot_hide_a_relay_extension(self):
        self.journal["Scopes"][0]["RelayLaunch"] = {"Schema": 1, "QualificationOnly": True}
        with self.assertRaises(ValueError):
            module.select_descriptor(self.journal, "beta")


if __name__ == "__main__":
    unittest.main()
