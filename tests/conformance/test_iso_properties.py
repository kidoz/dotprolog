"""Model, seed identity and replay evidence for generated weighted walks."""

import io
import tempfile
import unittest
import xml.etree.ElementTree as ET
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path
from unittest.mock import patch

import iso_group
import iso_history as history
import iso_properties as properties


class PropertyTests(unittest.TestCase):
    def test_walk_order_weights_duplicates_and_cut_scope(self):
        edges = (("a", "b", 3), ("a", "c", 1), ("b", "a", -5), ("b", "a", -5),
                 ("b", "c", 0), ("c", "a", 2))

        def answers(rule):
            return list(properties.Walk("a", 2, edges, rule).events())

        repeated = ["X=path(a,b,a) Y=-2"] * 2
        branch = ["X=path(a,b,c) Y=3"]
        last = ["X=path(a,c,a) Y=3"]
        self.assertEqual(answers("all"), repeated + branch + last + ["end"])
        self.assertEqual(answers("cycle"), repeated + last + ["end"])
        self.assertEqual(answers("first"), repeated + branch + ["end"])
        self.assertEqual(answers("no_return"), repeated + last + ["end"])
        # A committed first edge can lead to a dead end even when later choices would succeed.
        dead = properties.Walk("a", 2, (("a", "d", 0), *edges), "first")
        self.assertEqual(list(dead.events()), ["end"])

    def test_v1_seed_is_stable_and_the_default_range_is_nontrivial(self):
        self.assertEqual(properties.generate(6), properties.Walk("d", 3, (
            ("d", "d", 1), ("a", "a", 4), ("b", "c", -1), ("a", "c", 1),
            ("b", "d", 2), ("a", "d", -5), ("d", "d", 1)), "first"))
        self.assertEqual(list(properties.generate(6).events()), ["X=path(d,d,d,d) Y=3"] * 4 + ["end"])
        walks = [properties.generate(seed) for seed in range(16)]
        self.assertEqual({walk.rule for walk in walks}, {"first", "cycle", "all", "no_return"})
        self.assertEqual({walk.steps for walk in walks}, {2, 3})
        self.assertIn(["end"], [list(walk.events()) for walk in walks])
        self.assertEqual(len(set(walks)), 16)

    def test_seed_selection_preview_and_named_retry_are_exact(self):
        def preview(*args):
            with redirect_stdout(io.StringIO()) as out, patch.object(iso_group, "run") as run:
                self.assertEqual(iso_group.main([*args, "--list"]), 0)
                run.assert_not_called()
            return out.getvalue().splitlines()

        default = preview("--suite", "property")
        self.assertEqual(default, [f"property#walk_v1_{seed}\t{mode}\tmatrix"
                                   for seed in range(16) for mode in history.MODES])
        self.assertEqual(preview("--suite", "property", "--seed", "5", "--count", "3"), default[10:16])
        self.assertEqual(preview("--case", "property#walk_v1_6"), default[12:14])
        self.assertEqual(preview("--suite", "property", "--seed", "4294967295", "--route", "vm-il",
                                 "--mode", "Modern"), ["property#walk_v1_4294967295\tModern\tvm-il"])

    def test_bad_selections_never_start_a_build(self):
        for options in ("--seed -1", "--count 0", "--count 33", "--seed 4294967295 --count 2",
                        "--case walk_v1_01", "--case walk_v2_0", "--case walk_v1_4294967296",
                        "--case walk_v1_0 --seed 0", "--suite core", "--route il", "--groups"):
            with self.subTest(options=options), redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
                iso_group.main(["--suite", "property", *options.split(), "--list"])
        for args in (["--seed", "1"], ["--suite", "all", "--count", "3"], ["--failed", "--seed", "2"]):
            with redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
                iso_group.main([*args, "--list"])

    def test_replay_checks_saved_program_oracle_and_each_observed_trace(self):
        row = ("property#walk_v1_6", "Modern", "matrix")
        with tempfile.TemporaryDirectory() as tmp, patch.object(history, "ROOT", Path(tmp)), \
                redirect_stdout(io.StringIO()):
            directory = history.start([row])
            source = directory / "walk_v1_6.pl"
            events = directory / "walk_v1_6.events"
            self.assertIn("    !,\n", source.read_text())
            assembly = ET.Element("assemblies")
            test = ET.SubElement(ET.SubElement(assembly, "assembly", errors="0"),
                                 "test", name=history.test_name(*row), result="Pass")
            output = ET.SubElement(test, "output")
            output.text = "".join(f"{host} {event}\n" for host in ("expected", "vm", "il", "csharp", "nativeaot")
                                  for event in events.read_text().splitlines())
            path = directory / "xunit.xml"
            ET.ElementTree(assembly).write(path)
            history.finish(directory, [row], None, {}, 0)
            self.assertEqual(history.load(directory), {row: "passed"})
            for file in (source, events, path):
                original = file.read_text()
                file.write_text(original.replace("!,", "true,") if file == source else original.replace("Y=3", "Y=4"))
                with self.assertRaises(ValueError):
                    history.load(directory)
                file.write_text(original)

            test.set("result", "Fail")
            output.text = output.text.replace("nativeaot X=path(d,d,d,d) Y=3", "nativeaot X=wrong Y=3")
            ET.ElementTree(assembly).write(path)
            history.finish(directory, [row], None, {}, 2)
            with patch.object(iso_group, "run", return_value=0) as run:
                self.assertEqual(iso_group.main(["--failed"]), 0)
                run.assert_called_once_with([row], directory)
