"""Replay integrity and failure controls for the randomized campaign."""

import io
import json
import tempfile
import unittest
import xml.etree.ElementTree as ET
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch

import iso_group
import iso_history
import iso_properties
import iso_random


def simulate(directory, rows):
    xml = ET.Element("assemblies")
    assembly = ET.SubElement(xml, "assembly", errors="0")
    for row in rows:
        case, mode, route = row
        test = ET.SubElement(assembly, "test", name=iso_history.test_name(*row), result="Pass")
        events = iso_properties.mode_events(iso_properties.from_case(case).events(), mode)
        labels = ["expected", "vm", "il"] + (["csharp", "nativeaot"] if route == "matrix" else [])
        ET.SubElement(test, "output").text = "".join(f"{label} {event}\n" for label in labels for event in events)
    ET.ElementTree(xml).write(directory / "xunit.xml", encoding="utf-8")
    return 0


class RandomTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)

    def test_seed_prefix_independent_of_sample_size_and_route(self):
        self.assertEqual(iso_random.seeds(0, 5), [2198045872, 1231053654, 3744650106, 35982125, 2880325474])
        values = iso_random.seeds(iso_properties.MAX_SEED, 4096)
        self.assertEqual(len(set(values)), 4096)
        self.assertEqual(values[:16], iso_random.seeds(iso_properties.MAX_SEED, 16))
        self.assertTrue(all(0 <= n <= iso_properties.MAX_SEED for n in values))

    def test_last_batch_has_the_same_families_and_modes(self):
        first, second = iso_random.batches(12, 17, "matrix")
        self.assertEqual(len(first[1]), len(iso_properties.FAMILIES) * 32)
        self.assertEqual(len(second[1]), len(iso_properties.FAMILIES) * 2)
        last_seed = iso_random.seeds(12, 17)[-1]
        self.assertEqual(second[1], [(case, mode, "matrix")
                                    for case in iso_properties.selection(last_seed, 1, "all")
                                    for mode in ("StrictIso", "Modern")])

    def test_invalid_campaign_does_not_launch_a_process_or_publish_evidence(self):
        with patch.object(iso_group, "execute") as execute:
            for args in ((-1, 1, "matrix"), (2**32, 1, "matrix"), (0, 0, "vm-il"),
                         (0, 4097, "vm-il"), (0, 1, "vm")):
                with self.assertRaises(ValueError):
                    iso_random.run(self.root, *args)
            execute.assert_not_called()
        self.assertFalse(list(self.root.iterdir()))

    def test_first_failure_stops_later_batches_and_preserves_partial_plan(self):
        with patch.object(iso_group, "run", return_value=2) as run, redirect_stdout(io.StringIO()):
            self.assertEqual(iso_random.run(self.root, 123, 32, "vm-il"), 2)
            run.assert_called_once()
        folder, = self.root.iterdir()
        self.assertTrue((folder / "campaign.json").exists())
        self.assertFalse((folder / "summary.json").exists())
        with self.assertRaisesRegex(ValueError, "batch"):
            iso_random.verify(folder)

    def test_recheck_requires_all_modes_and_programs_even_with_a_passing_summary(self):
        with patch.object(iso_group, "execute", side_effect=simulate), redirect_stdout(io.StringIO()):
            self.assertEqual(iso_random.run(self.root, 0, 1, "matrix"), 0)
        folder, = self.root.iterdir()
        summary = json.loads((folder / "summary.json").read_text())
        self.assertEqual(summary, iso_random.verify(folder))
        self.assertEqual(summary["comparisons"], 2 * len(iso_properties.FAMILIES))
        run, = folder.glob("batch-*/run-*")
        traces = run / "traces.tsv"
        saved = traces.read_bytes()
        traces.write_bytes(saved[:-10])
        with self.assertRaisesRegex(ValueError, "Trace export"):
            iso_random.verify(folder)
        traces.write_bytes(saved)
        path = run / "plan.tsv"
        plan = path.read_text()
        path.write_text(plan.split("\n", 1)[1])
        with self.assertRaisesRegex(ValueError, "plan"):
            iso_random.verify(folder)
        path.write_text(plan)
        fixture = next(run.glob("*.pl"))
        fixture.write_text("changed.")
        with self.assertRaisesRegex(ValueError, "fixture"):
            iso_random.verify(folder)
