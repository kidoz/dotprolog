"""Verify release note selection and the collection of platform artifacts."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

SCRIPT = Path(__file__).with_name('collect-propack-release.py')
VERSION = '0.17.0'


class ReleaseNotesTests(unittest.TestCase):
    script = Path(__file__).resolve().with_name('extract-release-notes.py')

    def extract(self, tag, directory):
        return subprocess.run([sys.executable, str(self.script), tag], cwd=directory,
                              capture_output=True, encoding='utf-8')

    def test_selects_product_and_exact_version_and_stops_before_references(self):
        with tempfile.TemporaryDirectory() as directory:
            Path(directory, 'CHANGELOG.md').write_text(
                '## [Unreleased]\nDraft\n## [Propack 0.18.00]\nOther\n'
                '## [Propack 0.18.0] — Unreleased\n### Fixed\nPackage fix\n'
                '## [0.18.0] — 2026-11-18\nEngine fix\n[0.18.0]: link\n', encoding='utf-8')
            for tag, expected in [('propack-v0.18.0', '### Fixed\nPackage fix'), ('v0.18.0', 'Engine fix')]:
                result = self.extract(tag, directory)
                self.assertEqual(result.returncode, 0, result.stderr)
                self.assertEqual(result.stdout.strip(), expected)

    def test_rejects_missing_empty_or_duplicate_notes(self):
        with tempfile.TemporaryDirectory() as directory:
            heading = '## [Propack 1.2.3]\n'
            for text in ['## [1.2.3]\nOther product', heading + '\n## [1.2.3]\nOther product',
                         (heading + 'Fix\n') * 2]:
                Path(directory, 'CHANGELOG.md').write_text(text, encoding='utf-8')
                result = self.extract('propack-v1.2.3', directory)
                self.assertNotEqual(result.returncode, 0)
                self.assertEqual(result.stdout, '')

    def test_current_propack_version_has_notes(self):
        root = self.script.parents[2]
        version = ET.parse(root / 'src/DotProlog.Packages.Cli/Version.props').findtext('.//PropackVersion')
        result = self.extract('propack-v' + version, root)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertTrue(result.stdout.strip())


class ReleaseCollectionTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.inputs = self.root / 'inputs'
        for rid in ['linux-x64', 'win-x64', 'osx-arm64']:
            directory = self.inputs / ('propack-release-' + rid)
            directory.mkdir(parents=True)
            (directory / f'propack-{VERSION}-{rid}.zip').write_bytes(('native ' + rid).encode())
            (directory / f'DotProlog.Packages.Cli.{VERSION}.nupkg').write_bytes(('managed ' + rid).encode())
            self.checksum(directory)

    def tearDown(self):
        self.temporary.cleanup()

    @staticmethod
    def checksum(directory):
        sums = ''.join(hashlib.sha256(p.read_bytes()).hexdigest() + '  ' + p.name + '\n'
                       for p in sorted(directory.iterdir()) if p.name != 'SHA256SUMS')
        (directory / 'SHA256SUMS').write_text(sums)

    def collect(self):
        return subprocess.run([sys.executable, str(SCRIPT), '--version', VERSION, '--input', str(self.inputs),
                               '--output', str(self.root / 'output')], capture_output=True, text=True)

    def test_collects_all_native_binaries_and_one_portable_package(self):
        result = self.collect()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(len(list((self.root / 'output').iterdir())), 5)
        self.assertEqual((self.root / 'output' / f'DotProlog.Packages.Cli.{VERSION}.nupkg').read_bytes(), b'managed linux-x64')

    def test_modified_payload_is_rejected_before_output_is_created(self):
        target = next((self.inputs / 'propack-release-win-x64').glob('*.zip'))
        target.write_bytes(b'changed')
        self.assertNotEqual(self.collect().returncode, 0)
        self.assertFalse((self.root / 'output').exists())

    def test_missing_platform_is_rejected(self):
        target = next((self.inputs / 'propack-release-osx-arm64').glob('*.zip'))
        target.unlink()
        self.assertNotEqual(self.collect().returncode, 0)
        self.assertFalse((self.root / 'output').exists())

    def test_wrong_sbom_version_blocks_publication_even_with_matching_checksums(self):
        self.assertEqual(self.collect().returncode, 0)
        output = self.root / 'output'
        (output / 'sbom.json').write_text(json.dumps({'metadata': {'component': {'name': 'DotProlog.Packages.Cli', 'version': '0.0.0'}}}))
        self.checksum(output)
        result = subprocess.run([sys.executable, str(SCRIPT), '--version', VERSION, '--output', str(output), '--verify'], capture_output=True, text=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('SBOM identity', result.stderr)


if __name__ == '__main__':
    unittest.main()
