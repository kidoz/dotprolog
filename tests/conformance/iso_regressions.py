"""Store a reduced program and its model answers together as a standalone Prolog regression."""

import re
import tempfile
from pathlib import Path

import iso_properties

ROOT = Path(__file__).resolve().parent / "iso-regressions"
GROUPS = {
    "unification": ("8.2.1", "="), "sharing": ("8.5.4", "copy_term"),
    "backtracking": ("7.8.6", ";"), "arithmetic": ("9.1.1", "//"),
    "database": ("8.9.3", "retract"),
    "control": ("7.8.4", "!"),
    "collection": ("8.10.2", "bagof"),
    "terms": ("8.5.1", "functor"),
    "roundtrip": ("8.14.1", "read_term"),
    "syntax": ("5.1", "read_term"),
    "exceptions": ("7.8.9", "catch"),
    "streams": ("8.11.5", "open"),
    "positions": ("8.11.9", "set_stream_position"),
    "redirection": ("8.11.4", "set_output"),
    "fileterms": ("8.14.1", "read_term"),
    "operators": ("8.14.3", "op"),
    "readerflags": ("8.17.1", "set_prolog_flag"),
    "atoms": ("8.16.3", "sub_atom"),
    "numbers": ("8.16.8", "number_codes"),
    "floats": ("9.3.7", "sqrt"),
    "bits": ("9.4.6", "xor"),
    "ordering": ("8.4.4", "keysort"),
    "updates": ("8.9.5", "retractall"),
    "modules": ("6.2.5.2", "import"),
    "dcg": ("8.18.1.1", "phrase"),
    "all": ("8.6.1", "is"), "cycle": ("8.2.1", "="), "first": ("7.8.4", "!"), "no_return": ("8.15.1", "\\+"),
}


def valid_events(case, answers):
    if answers.count("end") != 1 or not all(answers):
        return False
    end = answers.index("end")
    if any(item.startswith("db ") for item in answers[:end]):
        return False
    family, _ = iso_properties.identity(case)
    tagged = [item for item in answers if item.startswith(("StrictIso ", "Modern "))]
    if family == "collection":
        if (len(tagged) != 2 or tagged != answers[end - 2:end]
                or tagged[0] != "StrictIso X=msort Y=unavailable"
                or not (tagged[1] == 'Modern X=msort Y="[]"' or tagged[1].startswith('Modern X=msort Y="."('))):
            return False
    elif family == "readerflags":
        if (tagged != answers[end - 2:end] or tagged != [
                "StrictIso X=escapes Y=extensions(syntax,syntax,syntax)",
                "Modern X=escapes Y=extensions(27,955,129680)"]):
            return False
    elif tagged:
        return False
    journal = answers[end + 1:]
    if family not in ("database", "updates"):
        return not journal
    return bool(journal) and all(item.startswith("db ") and item[3:].strip() for item in journal)


def inventory(directory):
    for path in sorted((directory / "iso-regressions").glob("*.pl")):
        lines = path.read_text(encoding="utf-8").splitlines()
        case = f"property#{path.stem}"
        if (not iso_properties.valid(case) or len(lines) < 4
                or not re.fullmatch(rf"% {case} (Modern|StrictIso) (matrix|vm-il)", lines[0])
                or not lines[1].startswith("% group ")):
            raise ValueError(f"Invalid regression header in {path}")
        group = tuple(lines[1].split()[2:])
        answers = [line[9:] for line in lines[2:] if line.startswith("% expect ")]
        if (group not in GROUPS.values() or not valid_events(case, answers)
                or not any(line.startswith(path.stem + "(X, Y) :-") for line in lines)):
            raise ValueError(f"Invalid regression group, answers or query in {path}")
        yield "differential#" + path.stem, *group


def save(row, program):
    case, mode, route = row
    if not iso_properties.valid(case):
        raise ValueError("Invalid property regression ID")
    name = case.split("#")[1]
    clause, predicate = GROUPS[program.rule]
    # The observed failing answer must never become the oracle. Freeze the independent model.
    body = (f"% group {clause} {predicate}\n"
            + "".join(f"% expect {event}\n" for event in program.events())
            + program.source(name))
    ROOT.mkdir(parents=True, exist_ok=True)
    path = ROOT / f"{name}.pl"
    with tempfile.TemporaryDirectory(dir=ROOT) as temp:
        draft = Path(temp) / path.name
        draft.write_text(f"% {case} {mode} {route}\n" + body, encoding="utf-8", newline="\n")
        try:
            # One atomic create. Never overwrite an existing oracle or a concurrent writer.
            path.hardlink_to(draft)
        except FileExistsError:
            first, _, existing = path.read_text(encoding="utf-8").partition("\n")
            if existing != body or not re.fullmatch(rf"% {case} (Modern|StrictIso) (matrix|vm-il)", first):
                raise ValueError(f"Regression conflict at {path}. Kept the existing file.") from None
            print(f"Regression already exists at {path}")
        else:
            print(f"Saved regression at {path}")
    print(f"Replay with just iso-matrix --case {name}")
