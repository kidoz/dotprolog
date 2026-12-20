"""The consolidated audit must reject stale or partial evidence."""

import json
import os
import subprocess
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path
from unittest.mock import patch

import iso_audit as audit


class AuditTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.directory = Path(tmp.name)

    def xml(self, name, cases):
        xml = ET.Element("assemblies")
        assembly = ET.SubElement(xml, "assembly", errors="0")
        for case in cases:
            ET.SubElement(assembly, "test", name=case, result="Pass")
        path = self.directory / name
        ET.ElementTree(xml).write(path)
        return path

    def test_full_run_isolates_replays_and_collects_all_stages(self):
        with patch.dict(os.environ, DOTPROLOG_ISO_CASE_ID="old", DOTPROLOG_SWI_PROMOTE="1"):
            with patch.object(subprocess, "run") as run:
                audit.run(self.directory)
        stages = {Path(c.kwargs["stdout"].name).stem: c for c in run.call_args_list}
        self.assertEqual(list(stages), ["execution", "random", "matrix", "swi", "managed", "generated", "plc", "coverage"])
        for call in stages.values():
            self.assertTrue(call.kwargs["check"])
            self.assertNotIn("DOTPROLOG_ISO_CASE_ID", call.kwargs["env"])
            self.assertNotIn("DOTPROLOG_SWI_PROMOTE", call.kwargs["env"])
        self.assertIn(audit.SWI_METHOD, stages["swi"].args[0])
        self.assertEqual(stages["coverage"].kwargs["env"]["DOTPROLOG_COVERAGE_ROOT"], str(self.directory))
        self.assertEqual(stages["execution"].kwargs["env"]["DOTPROLOG_RUN_AOT_TESTS"], "1")

    def test_failed_stage_stops_the_run_before_reporting(self):
        with patch.object(subprocess, "run", side_effect=subprocess.CalledProcessError(1, "dotnet")) as run:
            with self.assertRaises(subprocess.CalledProcessError):
                audit.run(self.directory)
        self.assertEqual(run.call_count, 1)
        self.assertFalse((self.directory / "audit.json").exists())

    def test_both_generated_hosts_required_and_duplicates_cannot_hide_missing_modes(self):
        names = audit.execution_cases()
        self.assertEqual(len(names), 10)
        native = "Integration.Tests.ExecutionConformanceTests.GeneratedResourceLimitsUnwindAndRecover(native: True)"
        self.assertIn(native, names)
        for cases in (names - {native}, [*names - {native}, next(iter(names - {native}))]):
            with self.assertRaises(ValueError):
                audit.passed_tests(self.xml("execution.xml", cases), names)
        path = self.xml("execution.xml", names)
        audit.passed_tests(path, names)
        path.write_text(path.read_text().replace('result="Pass"', 'result="Skip"', 1))
        with self.assertRaises(ValueError):
            audit.passed_tests(path, names)

    def test_unrun_or_surviving_mutant_invalidates_the_score(self):
        plan = audit.PLANS["plc"]
        method, = plan
        names = [f.name for f in plan[method]]
        summary = {"planned": names, "results": {method.split(".")[-1] + "-baseline": "passed"}}
        for status in ("survived", "invalid", "unrun"):
            summary["results"][names[0]] = status
            (self.directory / "summary.json").write_text(json.dumps(summary))
            with patch.object(audit.mutations, "classify", return_value="passed"):
                with self.assertRaisesRegex(ValueError, status):
                    audit.mutation_score(self.directory, plan)

    def test_passing_mutant_xml_cannot_be_reported_as_a_kill(self):
        plan = audit.PLANS["plc"]
        method, = plan
        label = method.split(".")[-1] + "-baseline"
        names = [f.name for f in plan[method]]
        summary = {"planned": names, "results": {label: "passed", names[0]: "killed"}}
        (self.directory / "summary.json").write_text(json.dumps(summary))
        for test in (label, names[0]):
            self.xml(test + ".xml", audit.mutations.expected(method))
        with self.assertRaisesRegex(ValueError, "evidence differs"):
            audit.mutation_score(self.directory, plan)

    def test_swi_comparison_requires_exact_order_and_all_routes(self):
        with patch.object(audit, "SWI_COUNT", 1):
            n = audit.SWI_FIRST
            self.xml("swi.xml", [f"{audit.SWI_METHOD}(seed: {n})"])
            (self.directory / "swi").mkdir()
            prefix = self.directory / "swi" / f"seed-{n}"
            prefix.with_suffix(".pl").write_text("go(ok).")
            trace = "".join(f"case{i} a b a\n" for i in range(40))
            for route in ("swi", "StrictIso-vm", "StrictIso-il", "Modern-vm", "Modern-il"):
                Path(f"{prefix}-{route}.txt").write_text(trace)
            self.assertEqual(audit.check_swi(self.directory)["comparisons"], 160)
            Path(f"{prefix}-Modern-il.txt").write_text(trace.replace("a b a", "a a b", 1))
            with self.assertRaisesRegex(ValueError, "SWI mismatch"):
                audit.check_swi(self.directory)

    def test_ambiguous_evidence_is_never_resolved_by_picking_the_latest_run(self):
        for name in ("run-1", "run-2"):
            (self.directory / name).mkdir()
        with self.assertRaisesRegex(ValueError, "Expected one"):
            audit.single(self.directory, "run-*")
