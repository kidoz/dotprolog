"""Run focused ISO audit cases after a Debug build. Exit 1 on differences."""

import argparse
import subprocess
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TOOL = ROOT / "src/DotProlog.Tool/bin/Debug/net10.0/dotnet-prolog.dll"
PLC = ROOT / "src/DotProlog.Compiler.Cli/bin/Debug/net10.0/plc.dll"

# Preparing even an unrelated Part 2 interface can change resolution in user.
MODULE = """:- module(other).
:- end_module(other).
"""
PLAIN = """token --> [a].
sample(_).
sample(_, _).
"""
# Each query gets a new process. No ordering assumption for current_predicate/1.
CASES = [
    ("indicator_name", "current_predicate(4/1)", "type_error(predicate_indicator,4/1)"),
    ("indicator_negative", "current_predicate(p/(-1))", "type_error(predicate_indicator,p/(-1))"),
    ("indicator_large", "current_predicate(p/300)", "failure"),
    (
        "indicator_snapshot",
        "findall(A, (current_predicate(sample/A), "
        "(current_predicate(sample/3) -> true ; assertz(sample(a,b,c)))), L), "
        "current_predicate(sample/3), (L = [_,_], sort(L,[1,2]) -> true ; throw(error(answers(L),_)))",
        "success",
    ),
    ("phrase_list", "phrase([a],[a])", "success"),
    ("phrase_rule", "phrase(token,[a],[])", "success"),
]
# Part 1 7.5.3 and Part 2 6.8 distinguish inspectability from export.
PROPERTIES = [
    ("dynamic_public", "predicate_property(local(_),public)", "success"),
    ("builtin_private", "predicate_property(var(_),private)", "success"),
    ("control_private", "predicate_property(true,private)", "success"),
]
PLAIN_ONLY = [
    # The input check is optional. Allow either consistent choice (8.18.1.3 g, 8.18.1.5).
    ("phrase_two", "phrase([a],foo)", "failure_or_list_error"),
    ("phrase_three", "phrase([a],foo,[])", "same_as_phrase_two"),
    ("negation_delayed", r"phrase(({T=[]},\+ [a|T]),[],[])", "success"),
    ("negation_unreached", r"phrase(({fail},\+ [a|_]),[],[])", "failure"),
    ("negation_reached", r"phrase(\+ [a|_],[],[])", "instantiation_error"),
    ("bagof_control", "bagof(X,_^(X=a),[a])", "success"),
    ("bagof_variable", "bagof(X,_^_,_)", "instantiation_error"),
    ("setof_variable", "setof(X,_^_,_)", "instantiation_error"),
]


def observe(directory, mode, backend, source):
    path = directory / "check.pl"
    path.write_text(source, encoding="utf-8")
    if backend == "il":
        output = directory / "program"
        subprocess.run(
            ["dotnet", PLC, path, "--mode", mode, "--output", output],
            cwd=directory,
            check=True,
            stdout=subprocess.DEVNULL,
            timeout=30,
        )
        command = ["dotnet", output / "PrologProgram.dll"]
    else:
        command = ["dotnet", TOOL, "run", "--mode", mode, path]
    try:
        result = subprocess.run(command, cwd=directory, capture_output=True, text=True, timeout=1)
    except subprocess.TimeoutExpired as exc:
        # Distinguish a slow startup from a goal that did not return.
        if b"ready" not in (exc.stdout or b""):
            raise
        return "timeout"
    if result.returncode or not result.stdout.startswith("ready\n"):
        raise RuntimeError(f"Runner exited {result.returncode}: {result.stderr} {result.stdout}")
    return result.stdout.split("\n", 1)[1].strip()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mode", choices=["strict-iso", "modern"], default="strict-iso")
    parser.add_argument("--backend", choices=["bytecode", "il"], default="bytecode")
    args = parser.parse_args()
    differences = 0
    allowed_input_results = ("failure", "type_error(list,foo)")
    phrase_two = None
    for context, prefix, cases in [
        ("plain", PLAIN, CASES + PLAIN_ONLY),
        ("module", MODULE + PLAIN, CASES),
        ("properties", MODULE + ":- dynamic(local/1).\n", PROPERTIES),
    ]:
        for name, goal, expected in cases:
            source = prefix + f"""
:- initialization(main).
main :- write(ready), nl, flush_output,
    catch((({goal}) -> R = success ; R = failure), error(E,_), R = E),
    (R == {expected} -> write(match) ; writeq(R)), nl.
"""
            with tempfile.TemporaryDirectory() as temp:
                actual = observe(Path(temp), args.mode, args.backend, source)
            if expected == "failure_or_list_error":
                phrase_two = actual
                match = actual in allowed_input_results
            elif expected == "same_as_phrase_two":
                match = actual == phrase_two and actual in allowed_input_results
                expected = f"same_as_phrase_two({phrase_two})"
            else:
                match = actual == "match"
            differences += not match
            status = "ok" if match else f"DIFF expected={expected} observed={actual}"
            print(f"{context}.{name} {status}", flush=True)
    return int(differences != 0)


if __name__ == "__main__":
    raise SystemExit(main())
