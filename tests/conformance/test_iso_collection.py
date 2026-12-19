"""Independent examples for grouping, copying, sort stability and mode-specific results."""

import io
import tempfile
import unittest
import xml.etree.ElementTree as ET
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch

import iso_history
import iso_properties as properties
import iso_regressions
import iso_shrink


class CollectionTests(unittest.TestCase):
    def test_seed_zero_stays_replayable(self):
        self.assertEqual(properties.generate(0, "collection"), properties.Collection((
            ("keep", "b", 64), ("skip", "b", "v2"), ("keep", "a", "v2"),
            ("keep", "b", -78), ("keep", "a", -78), ("keep", "b", 64))))

    def test_witness_groups_and_existential_qualification(self):
        program = properties.Collection((("keep", "b", 2), ("keep", "a", "z"),
                                         ("keep", "b", -1), ("keep", "b", 2)))
        events = [e for e in program.events() if e.startswith(("X=bag", "X=set"))]
        self.assertEqual(events, [
            'X=bag(a) Y="."(z,"[]")',
            'X=bag(b) Y="."(2,"."(-1,"."(2,"[]")))',
            'X=set(a) Y="."(z,"[]")',
            'X=set(b) Y="."(-1,"."(2,"[]"))',
            'X=bag_all Y="."(2,"."(z,"."(-1,"."(2,"[]"))))',
            'X=set_all Y="."(-1,"."(2,"."(z,"[]")))'])

    def test_findall_copies_are_fresh_but_keep_internal_aliases(self):
        program = properties.Collection((("keep", "a", 3), ("keep", "a", 3)))
        self.assertEqual(list(program.events())[:2], [
            'X=all Y="."(3,"."(3,"[]"))',
            'X=copies Y="."(copy(3,$0,$0),"."(copy(3,$1,$1),"[]"))'])

    def test_empty_goal_gives_empty_lists_and_no_groups(self):
        program = properties.Collection((("skip", "a", 2),))
        self.assertTrue(iso_regressions.valid_events("property#collection_v1_0", list(program.events())))
        self.assertEqual(properties.mode_events(program.events(), "Modern"), [
            'X=all Y="[]"', 'X=copies Y="[]"', 'X=empty Y="[]"',
            'X=sorted Y="[]"', 'X=keys Y="[]"', 'X=msort Y="[]"', "end"])

    def test_stable_keys_and_duplicate_policies(self):
        program = properties.Collection((("keep", "b", 9), ("keep", "a", 1),
                                         ("keep", "b", 2), ("keep", "b", 9)))
        shared = ['X=sorted Y="."(1,"."(2,"."(9,"[]")))',
                  'X=keys Y="."("-"(a,1),"."("-"(b,9),"."("-"(b,2),"."("-"(b,9),"[]"))))']
        self.assertEqual(properties.mode_events(program.events(), "Modern")[-4:],
                         shared + ['X=msort Y="."(1,"."(2,"."(9,"."(9,"[]"))))', "end"])
        self.assertEqual(properties.mode_events(program.events(), "StrictIso")[-4:],
                         shared + ["X=msort Y=unavailable", "end"])

    def test_replay_rejects_matching_backends_with_the_wrong_modes_oracle(self):
        case = "property#collection_v1_7"
        answers = list(properties.from_case(case).events())
        test = ET.Element("test")
        output = ET.SubElement(test, "output")
        for mode, other in (("Modern", "StrictIso"), ("StrictIso", "Modern")):
            selected = properties.mode_events(answers, mode)
            output.text = "".join(f"{host} {event}\n" for host in ("expected", "vm", "il") for event in selected)
            iso_history.paired_events(test, (case, mode, "vm-il"), "Pass", answers)
            with self.assertRaisesRegex(ValueError, "Incorrect property oracle"):
                iso_history.paired_events(test, (case, other, "vm-il"), "Pass", answers)

    def test_promoted_single_mode_failure_retains_both_expectations(self):
        case = "property#collection_v1_0"
        original = properties.from_case(case)
        (kept, reduced), = iso_shrink.candidates(original)
        self.assertEqual(kept, (1, 3, 4, 5, 6))
        with tempfile.TemporaryDirectory() as tmp, redirect_stdout(io.StringIO()), \
                patch.object(iso_regressions, "ROOT", Path(tmp) / "iso-regressions"):
            iso_regressions.save((case, "StrictIso", "vm-il"), reduced)
            path, = iso_regressions.ROOT.glob("*.pl")
            lines = path.read_text().splitlines()
            self.assertEqual([line[9:] for line in lines if line.startswith("% expect ")], list(original.events()))
            for mode in ("Modern", "StrictIso"):
                path.write_text("\n".join(line for line in lines if not line.startswith(f"% expect {mode} ")))
                with self.assertRaises(ValueError):
                    list(iso_regressions.inventory(Path(tmp)))
