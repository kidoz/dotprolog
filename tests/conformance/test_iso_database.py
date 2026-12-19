"""State transitions and post-query journal evidence for database properties."""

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


class DatabaseTests(unittest.TestCase):
    def test_seed_zero_keeps_the_same_edit_sequence(self):
        self.assertEqual(properties.generate(0, "database"), properties.Database((
            ("back", "v15"), ("back", "v16"), ("take", "absent"),
            ("back", "v15"), ("take", "v15"), ("front", "v41")), drain=False))

    def test_commands_expose_order_duplicates_and_first_removal(self):
        edits = (("front", "a"), ("back", "a"), ("take", "a"), ("take", "absent"))
        events = properties.Database(edits, drain=False).events()
        self.assertEqual([e for e in events if e.startswith("X=step")], [
            "X=step(front,a) Y=a", "X=step(front,a) Y=anchor", "X=step(front,a) Y=old",
            "X=step(back,a) Y=a", "X=step(back,a) Y=anchor", "X=step(back,a) Y=old", "X=step(back,a) Y=a",
            "X=step(take,a) Y=anchor", "X=step(take,a) Y=old", "X=step(take,a) Y=a"])

    def test_active_call_retains_removed_clause_and_throw_keeps_edits(self):
        program = properties.Database((("take", "absent"),), drain=False)
        self.assertEqual(list(program.events()), [
            "X=active Y=anchor", "X=active Y=old", "X=fresh Y=anchor", "X=fresh Y=new",
            "X=caught Y=failed", "X=caught Y=anchor", "X=caught Y=new", "X=caught Y=saved",
            "throw stop", "end", "db failed", "db anchor", "db new", "db saved", "db raised"])

    def test_retract_redo_excludes_insertions_and_preserves_duplicates(self):
        program = properties.Database((("back", "a"), ("front", "a")), drain=True)
        events = list(program.events())
        original = ["failed", "a", "anchor", "a", "new", "saved"]
        self.assertEqual(events[events.index("X=removed Y=failed"):],
                         [f"X=removed Y={v}" for v in original] + ["end"] + [f"db redo({v})" for v in original])

    def test_reduction_keeps_each_observable_edit_and_the_final_journal(self):
        for seed in (*range(16), properties.MAX_SEED):
            program = properties.generate(seed, "database")
            kept, smaller = next(iso_shrink.candidates(program))
            self.assertEqual(kept, tuple(i for i, (_, v) in enumerate(program.facts, 1) if v != "absent"))
            self.assertEqual(list(smaller.events()), list(program.events()))
            self.assertEqual(smaller.drain, bool(seed % 2))

    def test_passing_replay_cannot_drop_the_last_write_after_an_exception(self):
        key = ("property#database_v1_0", "Modern", "matrix")
        model = list(properties.from_case(key[0]).events())
        test = ET.Element("test")
        output = ET.SubElement(test, "output")
        trace = "".join(f"{host} {event}\n" for host in ("expected", "vm", "il", "csharp", "nativeaot")
                        for event in model)
        output.text = trace
        self.assertEqual(iso_history.paired_events(test, key, "Pass", model)[-1][4:], ("db raised",) * 5)
        for host in ("expected", "vm", "il", "csharp", "nativeaot"):
            output.text = trace.replace(f"{host} db raised\n", "")
            with self.assertRaises(ValueError):
                iso_history.paired_events(test, key, "Pass", model)

    def test_promoted_oracle_requires_a_journal_only_after_exhaustion(self):
        case = "property#database_v1_0"
        with tempfile.TemporaryDirectory() as tmp, redirect_stdout(io.StringIO()), \
                patch.object(iso_regressions, "ROOT", Path(tmp) / "iso-regressions"):
            _, reduced = next(iso_shrink.candidates(properties.from_case(case)))
            iso_regressions.save((case, "Modern", "vm-il"), reduced)
            path, = iso_regressions.ROOT.glob("*.pl")
            source = path.read_text()
            self.assertIn("% expect db raised\n", source)
            for bad in (source.replace("% expect end", "% expect db stale\n% expect end"),
                        source.replace("% expect db raised", "% expect throw stop"),
                        source.replace("% expect db raised", "% expect db "),
                        "\n".join(line for line in source.splitlines() if not line.startswith("% expect db "))):
                path.write_text(bad)
                with self.assertRaises(ValueError):
                    list(iso_regressions.inventory(Path(tmp)))
        self.assertFalse(iso_regressions.valid_events("property#walk_v1_0", ["end", "db stale"]))
