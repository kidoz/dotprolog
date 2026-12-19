#!/usr/bin/env python3
"""Print one tagged DotProlog or Propack release from the shared changelog."""
import argparse
from pathlib import Path
import re
import sys


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('tag', help='vX.Y.Z or propack-vX.Y.Z')
    args = parser.parse_args()
    tag = re.fullmatch(r'(propack-)?v([0-9]+\.[0-9]+\.[0-9]+)', args.tag)
    if not tag:
        parser.error('Expected vX.Y.Z or propack-vX.Y.Z.')
    label = ('Propack ' if tag[1] else '') + tag[2]
    heading = f'## [{label}]'
    lines = Path('CHANGELOG.md').read_text(encoding='utf-8').splitlines()
    starts = [i for i, line in enumerate(lines) if line.partition(' — ')[0] == heading]
    if len(starts) != 1:
        parser.error(f'Expected exactly one {heading} section in CHANGELOG.md.')
    body = []
    for line in lines[starts[0] + 1:]:
        if line.startswith('## ') or re.match(r'^\[[^]]+\]: ', line):
            break
        body.append(line)
    notes = '\n'.join(body).strip()
    if not notes:
        parser.error(f'Empty {heading} section in CHANGELOG.md.')
    sys.stdout.buffer.write((notes + "\n").encode("utf-8"))


if __name__ == '__main__':
    main()
