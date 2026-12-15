import os
import shutil
import sys
import tempfile
import unittest
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "src"))

from domain.ledger import ADDED, INSTALLED, MODIFIED  # noqa: E402
from infrastructure.patcher_gateway import PatchFailed, PatcherGateway  # noqa: E402
from infrastructure.settings_store import SettingsStore  # noqa: E402

sys.path.insert(0, os.path.join(ROOT, "tests", "ui"))
from schema_fixtures import FIXTURES  # noqa: E402
from schema_patcher import engine  # noqa: E402


class WorkSetCfgTests(unittest.TestCase):
    def test_preview_apply_and_recheck(self):
        with tempfile.TemporaryDirectory() as base:
            workset = os.path.join(base, "Test WorkSet")
            schemas = os.path.join(workset, "Standards", "OpenPlant", "Schemas")
            os.makedirs(schemas)
            cfg = workset + ".cfg"
            original = b"\xef\xbb\xbf# WorkSet\r\n%if defined (TEST)\r\n%endif"
            with open(cfg, "wb") as stream:
                stream.write(original)
            gateway = PatcherGateway()
            snapshot, plan = gateway.check(schemas, "workset_autoload")
            self.assertEqual(len(snapshot.pending), 1)
            with open(cfg, "rb") as stream:
                self.assertEqual(stream.read(), original)
            result = engine.apply_plan(plan, os.path.join(base, "backups"), check_processes=False)
            with open(result.files[0]["backup"], "rb") as stream:
                self.assertEqual(stream.read(), original)
            with open(cfg, "rb") as stream:
                output = stream.read()
            self.assertTrue(output.startswith(original + b"\r\n\r\n"))
            self.assertIn(b"%level User\r\n    MS_ADDINPATH < $(CINF_USERS_PLUGINS)", output)
            snapshot, _ = gateway.check(cfg, "workset_autoload")
            self.assertEqual(snapshot.count(INSTALLED), 1)
            with open(cfg, "ab") as stream:
                stream.write(b"MS_DGNAPPS > SteelSectionProbe\r\n")
            _, conflict = gateway.check(cfg, "workset_autoload")
            self.assertTrue(conflict.blocked)

    def test_upgrade_only_changes_legacy_condition(self):
        from schema_patcher.workset_cfg import _BLOCK, _LEGACY_CONDITION, _MODELER_CONDITION

        with tempfile.TemporaryDirectory() as base:
            workset = os.path.join(base, "Test")
            os.makedirs(workset)
            cfg = workset + ".cfg"
            legacy = _BLOCK.replace(_MODELER_CONDITION, _LEGACY_CONDITION)
            legacy = legacy.replace("    %level User", "    # Keep this comment.\n    %level User")
            with open(cfg, "wb") as stream:
                stream.write(legacy.encode("ascii"))
            snapshot, plan = PatcherGateway().check(cfg, "workset_autoload")
            self.assertEqual(snapshot.count(MODIFIED), 1)
            output, _ = engine.build_new_files(plan)["workset_cfg"]
            self.assertEqual(output, legacy.replace(_LEGACY_CONDITION, _MODELER_CONDITION).encode("ascii"))


@unittest.skipUnless(all(os.path.isfile(p) for p in FIXTURES.values()), "原始 Schema 备份不存在")
class GatewayTests(unittest.TestCase):
    def setUp(self):
        self.base = os.path.join(ROOT, "tests", ".work", uuid.uuid4().hex)
        self.schema = os.path.join(self.base, "Schemas")
        os.makedirs(self.schema)
        for name, source in FIXTURES.items():
            shutil.copyfile(source, os.path.join(self.schema, name))

    def tearDown(self):
        shutil.rmtree(self.base, ignore_errors=True)

    def test_check_apply_recheck(self):
        gateway = PatcherGateway()
        self.assertEqual([f.key for f in gateway.features()],
                         ["trunnion", "pipe_clamp", "iso_tag", "iso_schema", "valve_actuator",
                          "local_instruments", "surface_instrument", "valve_cel", "ball_valve", "butterfly_valve",
                          "gate_valve", "diaphragm_valve", "relief_valve", "check_valve", "pipe_nipple", "all", "workset_autoload"])
        snap, plan = gateway.check(self.schema, "all")
        self.assertEqual((snap.count(ADDED), snap.count(MODIFIED), len(snap.pending)), (12, 3, 15))
        self.assertTrue(all(e.file_lines > 1000 for e in snap.entries))
        self.assertIn("只读检查", gateway.detailed_log(plan))
        with self.assertRaises(PatchFailed):
            gateway.apply(plan, os.path.join(self.schema, "inside"))
        # 写入路径与 OPM 运行检测由引擎负责，这里只验证适配：OPM 未运行时才写
        if gateway.running_opm():
            self.skipTest("OPM 正在运行，跳过写入")
        outcome, log = gateway.apply(plan, os.path.join(self.base, "backup"))
        self.assertTrue(os.path.isfile(outcome.log_path))
        self.assertEqual(len(outcome.files), 3)
        self.assertIn("修改后第", log)
        again, _ = gateway.check(self.schema, "all")
        self.assertTrue(again.nothing_to_do)
        self.assertEqual(again.count(INSTALLED), len(again.entries))

    def test_cel_profiles_are_independent(self):
        gateway = PatcherGateway()
        if gateway.running_opm():
            self.skipTest("OPM 正在运行，跳过写入")
        for feature in ("local_instruments", "ball_valve", "relief_valve", "pipe_nipple"):
            snap, plan = gateway.check(self.schema, feature)
            self.assertTrue(snap.pending, feature)
            gateway.apply(plan, os.path.join(self.base, feature))
        for feature in ("local_instruments", "ball_valve", "relief_valve", "pipe_nipple"):
            snap, _ = gateway.check(self.schema, feature)
            self.assertTrue(snap.nothing_to_do, feature)
        xml = os.path.join(self.schema, "OpenPlant_3D_Supplemental_Modeling.01.08.ecschema.xml")
        with open(xml, encoding="utf-8-sig") as stream:
            data = stream.read()
        for name in ("CelInstrumentComponent", "CelBallValveComponent",
                     "CelReliefValveComponent", "CelNipplePipeComponent"):
            self.assertIn(">" + name + "<", data)

    def test_settings_fallback_and_roundtrip(self):
        legacy = os.path.join(self.base, "legacy.json")
        with open(legacy, "w", encoding="utf-8-sig") as stream:
            stream.write('{"schema_dir": "A", "backup_dir": "B", "feature": "iso_tag"}')
        store = SettingsStore(os.path.join(self.base, "new", "s.json"), legacy)
        self.assertEqual(store.load()["feature"], "iso_tag")
        store.save({"schema_dir": "C", "backup_dir": "D", "feature": "all"})
        self.assertEqual(store.load()["schema_dir"], "C")
        self.assertEqual(SettingsStore(os.path.join(self.base, "x.json"), os.path.join(self.base, "y.json")).load()["schema_dir"], "")


if __name__ == "__main__":
    unittest.main()
