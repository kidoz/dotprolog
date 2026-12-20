"""Offline checks for the mutation plan and the evidence required to count a kill."""

import io
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path
from unittest.mock import patch

import conformance_mutations as mutations


class MutationTests(unittest.TestCase):
    def test_targets_are_unique_and_still_match(self):
        names = set()
        plans = mutations.FAULTS | mutations.GENERATED_FAULTS | mutations.PLC_FAULTS
        for method, faults in plans.items():
            for fault in faults:
                with self.subTest(fault=fault.name):
                    self.assertNotIn(fault.name, names)
                    names.add(fault.name)
                    source = mutations.ROOT / "src" / ("DotProlog." + fault.source)
                    self.assertEqual(source.read_text(encoding="utf-8").count(fault.before), 1)
                    self.assertNotEqual(fault.before, fault.after)
                    rows = mutations.expected(method, fault)
                    if method == mutations.PLC:
                        self.assertEqual(len(rows), 2)
                        self.assertEqual(sum(bool(message) for message in rows.values()), 1 if fault.strict_only else 2)
                        continue
                    for mode in mutations.MODES:
                        if method == mutations.GENERATED:
                            self.assertEqual(len(rows), 2)
                            for name, message in rows.items():
                                if fault.native_only and "nativeAot: False" in name:
                                    self.assertIsNone(message)
                                    continue
                                failures = [line for line in message.splitlines()
                                            if f"/{mode}/" in line and line.endswith(fault.symptom)]
                                self.assertEqual(len(failures), 2)
                        else:
                            self.assertTrue(any(message for name, message in rows.items() if f"mode: {mode}" in name))
        self.assertEqual(len(names), 31)

    def setUp(self):
        self.fault = next(f for f in mutations.FAULTS[mutations.ANSWERS] if f.name == "vm-cut")
        self.report = ET.Element("assemblies")
        self.cases = ET.SubElement(ET.SubElement(self.report, "assembly"), "collection")
        for mode in ("StrictIso", "Modern"):
            for caller in (True, False):
                for provider in (True, False):
                    name = f"{mutations.ANSWERS}(mode: {mode}, compiledCaller: {caller}, compiledProvider: {provider})"
                    test = ET.SubElement(self.cases, "test", name=name, result="Fail")
                    route = ("compiled" if caller else "consulted") + ("-to-compiled" if provider else "-to-consulted")
                    failure = ("once_scope answer 3 expected outside, got a." if caller
                               else "direct_cut answer 2 expected exhaustion, got a.")
                    ET.SubElement(ET.SubElement(test, "failure"), "message").text = (
                        f"System.InvalidOperationException : behavior/{mode}/{route}/{failure}"
                    )

    def classify(self, code=2, baseline=False):
        return mutations.classify(io.BytesIO(ET.tostring(self.report)), code, mutations.ANSWERS,
                                  None if baseline else self.fault)

    def test_only_the_expected_vm_failures_count(self):
        self.assertEqual(self.classify(), "killed")
        self.assertEqual(self.classify(code=1), "invalid")
        self.assertEqual(self.classify(baseline=True), "invalid")
        self.cases.find(".//message").text = "fixture failed to load"
        self.assertEqual(self.classify(), "invalid")

    def test_compiled_caller_must_detect_the_bytecode_cut_in_once(self):
        self.cases[0].set("result", "Pass")
        self.cases[0][:] = []
        self.assertEqual(self.classify(), "invalid")

    def test_compiled_cut_must_leave_consulted_callers_unaffected(self):
        self.fault = next(f for f in mutations.FAULTS[mutations.ANSWERS] if f.name == "compiled-cut")
        for case in self.cases:
            if "compiledCaller: False" in case.get("name"):
                case.set("result", "Pass")
                case[:] = []
            else:
                message = case.find("failure/message")
                message.text = message.text.split("/once_scope")[0] + "/direct_cut answer 2 expected exhaustion, got a."
        self.assertEqual(self.classify(), "killed")
        self.cases[2].set("result", "Fail")
        self.assertEqual(self.classify(), "invalid")

    def test_skipped_duplicate_and_missing_rows_invalidate_the_run(self):
        self.cases[0].set("result", "Skip")
        self.assertEqual(self.classify(), "invalid")
        self.cases.remove(self.cases[0])
        self.assertEqual(self.classify(), "invalid")
        self.cases.append(self.cases[0])
        self.assertEqual(self.classify(), "invalid")

    def test_all_green_is_a_survivor_only_with_a_successful_host(self):
        for test in self.cases:
            test.set("result", "Pass")
            test[:] = []
        self.assertEqual(self.classify(code=0), "survived")
        self.assertEqual(self.classify(code=0, baseline=True), "passed")
        self.assertEqual(self.classify(code=2), "invalid")

    def test_invalid_run_restores_the_original_before_recovery_and_stops(self):
        steps = []
        with tempfile.TemporaryDirectory() as directory:
            work = Path(directory)
            source = work / "src" / ("DotProlog." + self.fault.source)
            source.parent.mkdir(parents=True)
            source.write_text(self.fault.before, encoding="utf-8")

            def run(work, output, method, label, fault=None):
                steps.append((label, source.read_text(encoding="utf-8")))
                return "invalid" if fault else "passed"

            with (patch.object(mutations, "FAULTS", {mutations.ANSWERS: [self.fault, self.fault]}),
                  patch.object(mutations, "run_tests", run), patch.object(mutations, "digest", return_value="clean")):
                mutations.campaign(work, work, lambda label, status: status)
        self.assertEqual(steps, [
            ("ConsultedAndDirectIlAnswers-baseline", self.fault.before),
            ("vm-cut", self.fault.after),
            ("ConsultedAndDirectIlAnswers-recovery", self.fault.before),
        ])


class StandaloneMutationTests(unittest.TestCase):
    def setUp(self):
        self.faults = {f.name: f for f in mutations.PLC_FAULTS[mutations.PLC]}
        self.report = ET.Element("assemblies")
        self.cases = ET.SubElement(ET.SubElement(self.report, "assembly"), "collection")
        for mode in ("strict-iso", "modern"):
            ET.SubElement(self.cases, "test", name=f'{mutations.PLC}(mode: "{mode}")', result="Pass")

    def mismatch(self, index, managed, native):
        case = self.cases[index]
        case.set("result", "Fail")
        case[:] = []
        mode = ("strict-iso", "modern")[index]
        ET.SubElement(ET.SubElement(case, "failure"), "message").text = (
            f"System.InvalidOperationException : plc/{mode} managed=[{managed}] nativeaot=[{native}]"
        )

    def classify(self, name, code=2):
        return mutations.classify(io.BytesIO(ET.tostring(self.report)), code, mutations.PLC, self.faults[name])

    def test_conditional_requires_the_complete_negation_trace_on_both_hosts(self):
        first = "conditional expected [a,then_again,fallback] got [a,then_again,a,then_again,b,then_again,fallback]"
        error = first + "; negated_probe expected [short,propagated] got [unexpected_redo]"
        for index in (0, 1):
            self.mismatch(index, error, error)
        self.assertEqual(self.classify("plc-condition"), "killed")
        self.mismatch(1, error, first)
        self.assertEqual(self.classify("plc-condition"), "invalid")

    def test_ignored_mode_requires_a_matching_modern_control(self):
        self.assertEqual(self.classify("plc-mode", code=0), "survived")
        error = "profile expected [strict_iso] got [modern]"
        self.mismatch(0, error, error)
        self.assertEqual(self.classify("plc-mode"), "killed")
        self.cases[1].set("result", "Skip")
        self.assertEqual(self.classify("plc-mode"), "invalid")
        self.cases.remove(self.cases[1])
        self.assertEqual(self.classify("plc-mode"), "invalid")

    def test_halt_status_requires_both_hosts_and_modes(self):
        error = "stop_status expected exit 37, got 0"
        for index in (0, 1):
            self.mismatch(index, error, error)
        self.assertEqual(self.classify("plc-halt-status"), "killed")
        self.mismatch(1, "", error)
        self.assertEqual(self.classify("plc-halt-status"), "invalid")

    def test_native_error_must_be_isolated_from_managed_il(self):
        first = "direct_cut expected [a] got [a,a,b,other]"
        error = first + "; then_cut expected [a,again] got [a,again,outside]"
        for index in (0, 1):
            self.mismatch(index, first, first)
        self.assertEqual(self.classify("plc-cut"), "invalid")
        for index in (0, 1):
            self.mismatch(index, "", error)
        self.assertEqual(self.classify("plc-native-only-cut"), "killed")
        self.assertEqual(self.classify("plc-cut"), "invalid")
        for index in (0, 1):
            self.mismatch(index, error, error)
        self.assertEqual(self.classify("plc-native-only-cut"), "invalid")
        self.assertEqual(self.classify("plc-cut"), "killed")
        self.assertEqual(self.classify("plc-cut", code=1), "invalid")
        self.mismatch(1, error, error.replace("a,a,b", "a,b"))
        self.assertEqual(self.classify("plc-cut"), "invalid")
        self.cases[1].find("failure/message").text = "NativeAOT publish failed"
        self.assertEqual(self.classify("plc-cut"), "invalid")


class GeneratedMutationTests(unittest.TestCase):
    def setUp(self):
        self.faults = {f.name: f for f in mutations.GENERATED_FAULTS[mutations.GENERATED]}
        self.report = ET.Element("assemblies")
        self.cases = ET.SubElement(ET.SubElement(self.report, "assembly"), "collection")
        for native, host in ((False, "managed"), (True, "nativeaot")):
            name = f"{mutations.GENERATED}(nativeAot: {native})"
            case = ET.SubElement(self.cases, "test", name=name, result="Fail")
            lines = [f"System.InvalidOperationException : behavior/{host}"]
            for mode in ("StrictIso", "Modern"):
                lines.extend([
                    f"behavior/{mode}/consulted-to-consulted",
                    f"behavior/{mode}/compiled-to-compiled/direct_cut answer 2 expected exhaustion, got a.",
                    f"behavior/{mode}/compiled-to-consulted/direct_cut answer 2 expected exhaustion, got a.",
                    f"behavior/{mode}/consulted-to-compiled",
                ])
            ET.SubElement(ET.SubElement(case, "failure"), "message").text = "\n".join(lines)

    def classify(self, name="csharp-cut"):
        return mutations.classify(io.BytesIO(ET.tostring(self.report)), 2, mutations.GENERATED, self.faults[name])

    def test_vm_cut_requires_both_symptoms_on_both_hosts(self):
        for case, host in zip(self.cases, ("managed", "nativeaot")):
            message = case.find("failure/message")
            lines = [f"System.InvalidOperationException : behavior/{host}"]
            for mode in ("StrictIso", "Modern"):
                lines.extend([
                    f"behavior/{mode}/consulted-to-consulted/direct_cut answer 2 expected exhaustion, got a.",
                    f"behavior/{mode}/compiled-to-compiled/once_scope answer 3 expected outside, got a.",
                    f"behavior/{mode}/compiled-to-consulted/once_scope answer 3 expected outside, got a.",
                    f"behavior/{mode}/consulted-to-compiled/direct_cut answer 2 expected exhaustion, got a.",
                ])
            message.text = "\n".join(lines)
        self.assertEqual(self.classify("generated-vm-cut"), "killed")
        message = self.cases[1].find("failure/message")
        message.text = message.text.replace("/once_scope answer 3 expected outside, got a.", "", 1)
        self.assertEqual(self.classify("generated-vm-cut"), "invalid")

    def test_exact_emitter_failure_requires_both_hosts_and_the_right_fault(self):
        self.assertEqual(self.classify(), "killed")
        self.assertEqual(self.classify("generated-vm-cut"), "invalid")
        self.assertEqual(self.classify("csharp-condition"), "invalid")
        self.cases[1].set("result", "Pass")
        self.cases[1][:] = []
        self.assertEqual(self.classify(), "invalid")
        self.cases[1].set("result", "Skip")
        self.assertEqual(self.classify(), "invalid")
        self.cases.remove(self.cases[1])
        self.assertEqual(self.classify(), "invalid")

    def test_native_publish_failure_or_managed_replay_cannot_count_as_a_kill(self):
        message = self.cases[1].find("failure/message")
        message.text = self.cases[0].findtext("failure/message")
        self.assertEqual(self.classify(), "invalid")
        message.text = "Generated-C# NativeAOT publish failed"
        self.assertEqual(self.classify(), "invalid")

    def test_native_only_fault_requires_a_clean_managed_control(self):
        self.assertEqual(self.classify("native-only-cut"), "invalid")
        self.cases[0].set("result", "Pass")
        self.cases[0][:] = []
        self.assertEqual(self.classify("native-only-cut"), "killed")
        self.assertEqual(self.classify(), "invalid")
        self.cases[0].set("result", "Skip")
        self.assertEqual(self.classify("native-only-cut"), "invalid")

    def test_partial_or_duplicate_route_trace_is_invalid(self):
        message = self.cases[0].find("failure/message")
        lines = message.text.splitlines()
        message.text = "\n".join(lines[:-1])
        self.assertEqual(self.classify(), "invalid")
        message.text = "\n".join(lines[:-1] + [lines[1]])
        self.assertEqual(self.classify(), "invalid")


if __name__ == "__main__":
    unittest.main()
