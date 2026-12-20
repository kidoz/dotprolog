"""Run isolated semantic mutations against managed, generated C# or standalone plc tests."""

import argparse
import hashlib
import json
import os
import platform
import shutil
import signal
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from dataclasses import dataclass, replace
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
MODES = ("StrictIso", "Modern")
BOUNDARY = "DotProlog.Compiler.Tests.BuiltinBoundaryTests.NamedGoalsHaveExactlyOneSolution"
ANSWERS = "Integration.Tests.BehaviorConformanceTests.ConsultedAndDirectIlAnswers"
PROGRAMS = "Integration.Tests.ModuleConformanceTests.ConsultedAndDirectIlPrograms"
GENERATED = "Integration.Tests.BehaviorConformanceTests.GeneratedAnswersUnderManagedAndNativeExecution"
PLC = "Integration.Tests.BehaviorConformanceTests.StandaloneCompilerRejectsMalformedSourceAndPublishesAnswerTrace"
PROJECTS = {
    BOUNDARY: "tests/DotProlog.Compiler.Tests/DotProlog.Compiler.Tests.csproj",
    ANSWERS: "tests/Integration/Integration.Tests.csproj",
    PROGRAMS: "tests/Integration/Integration.Tests.csproj",
    GENERATED: "tests/Integration/Integration.Tests.csproj",
    PLC: "tests/Integration/Integration.Tests.csproj",
}


@dataclass(frozen=True)
class Fault:
    name: str
    source: str
    before: str
    after: str
    symptom: str
    caller: bool | None = None  # Caller that sees the primary symptom, or both.
    native_only: bool = False
    strict_only: bool = False
    other_caller_symptom: str | None = None

    def symptom_for(self, caller):
        return self.symptom if self.caller in (None, caller) else self.other_caller_symptom


CUT = "direct_cut answer 2 expected exhaustion, got a."
CONDITION = "conditional answer 3 expected fallback, got a."
# Compiled callers reach the bytecode cut in the standard library's once/1.
VM_CUT = Fault("vm-cut", "Runtime/Machine.cs", "CutTo((int)_stack[_e + FrameCutBarrier].Integer);",
               "CutTo(_b);", CUT, False, other_caller_symptom="once_scope answer 3 expected outside, got a.")
COMPILED_CUT = "_machine.CutTo((int)_machine._stack[_machine._e + FrameCutBarrier].Integer);"
# Simulate an incorrect assumption that statically compiled cuts require a JIT.
NATIVE_CUT = Fault("native-only-cut", "Runtime/Machine.cs", COMPILED_CUT,
                   "if (global::System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)\n"
                   "            {\n                " + COMPILED_CUT + "\n            }", CUT, True, native_only=True)
IL_CONDITION = Fault("il-condition", "CodeGen.IL/IlAssemblyEmitter.cs", "op.ToString(),",
                     "op == OpCode.CutTo ? nameof(OpCode.SoftCut) : op.ToString(),", CONDITION, True)
PLC_CUT = ("direct_cut expected [a] got [a,a,b,other]; "
           "then_cut expected [a,again] got [a,again,outside]")
PLC_FAULTS = {
    PLC: [
        Fault("plc-halt-status", "CodeGen.IL/IlProgramHost.cs", "RunResult.Halted => engine.Machine.ExitCode,",
              "RunResult.Halted => 0,", "stop_status expected exit 37, got 0"),
        Fault("plc-mode", "Compiler.Cli/Program.cs", "assembly, libraryFiles, mode, overrides, symbols);",
              "assembly, libraryFiles, PrologLanguageMode.Modern, overrides, symbols);",
              "profile expected [strict_iso] got [modern]", strict_only=True),
        Fault("plc-cut", "CodeGen.IL/IlAssemblyEmitter.cs", "op.ToString(),",
              "op == OpCode.Cut ? nameof(OpCode.Jump) : op.ToString(),", PLC_CUT),
        replace(IL_CONDITION, name="plc-condition",
                symptom="conditional expected [a,then_again,fallback] got [a,then_again,a,then_again,b,then_again,fallback]; "
                        "negated_probe expected [short,propagated] got [unexpected_redo]"),
        replace(NATIVE_CUT, name="plc-native-only-cut", symptom=PLC_CUT),
    ],
}
EMITTER = "CodeGen.CSharp/CompiledProgramEmitter.cs"
GENERATED_FAULTS = {
    GENERATED: [
        Fault("csharp-cut", EMITTER, 'OpCode.Cut => $"execution.Cut({next})"',
              'OpCode.Cut => $"execution.Jump({next})"', CUT, True),
        Fault("csharp-condition", EMITTER, 'OpCode.CutTo => $"execution.CutTo({a}, {next})"',
              'OpCode.CutTo => $"execution.SoftCut({a}, {next})"', CONDITION, True),
        replace(VM_CUT, name="generated-vm-cut"),
        NATIVE_CUT,
    ],
}
FAULTS = {
    BOUNDARY: [
        Fault("mod-big", "Runtime/ArithmeticEvaluator.cs", "bigRemainder + right.Big : bigRemainder",
              "bigRemainder - right.Big : bigRemainder", "signed_division"),
        Fault("mod-small", "Runtime/ArithmeticEvaluator.cs", "remainder + right.Integer : remainder",
              "remainder - right.Integer : remainder", "signed_division"),
        Fault("sort-duplicates", "Runtime/SortBuiltins.cs", "descending: false, dedupe: true",
              "descending: false, dedupe: false", "existential_set"),
        Fault("asserta-last", "Runtime/DatabaseBuiltins.cs", '"asserta", 1, static machine => Assert(machine, atEnd: false)',
              '"asserta", 1, static machine => Assert(machine, atEnd: true)', "database_order"),
    ],
    ANSWERS: [
        Fault("large-arity", "Runtime/TermBuiltins.cs", ': PrologErrors.Representation(machine, "max_arity");',
              ': PrologErrors.Representation(machine, "integer");',
              "arity_limit answer 3 expected large, got exhaustion."),
        Fault("flag-culprit", "Runtime/PrologFlagBuiltins.cs",
              '_ => throw PrologErrors.Domain(machine, "prolog_flag", flag),',
              '_ => throw PrologErrors.Domain(machine, "prolog_flag", value),',
              "date_flag answer 1 expected rejected, got exhaustion."),
        Fault("memory-culprit", "Runtime/Machine.cs", '_memoryAtom = _symbols.InternAtom("memory");',
              '_memoryAtom = _symbols.InternAtom("other");', "heap_bound expected one memory, got [unexpected]."),
        Fault("number-syntax", "Runtime/TextBuiltins.cs", 'SyntaxErrorTerm(machine, "illegal_number")',
              'SyntaxErrorTerm(machine, "other")', "bad_number answer 1 expected chars, got exhaustion."),
        Fault("system-error", "Runtime/PrologErrors.cs", 'machine.Symbols.InternAtom("system_error")',
              'machine.Symbols.InternAtom("other_error")', "input_fault expected one system, got [unexpected]."),
        Fault("halt-status", "Runtime/CoreBuiltins.cs", "machine.RequestHalt(status);",
              "machine.RequestHalt(status + 1);", "stop_status expected Halted(37), got Halted(38)."),
        Fault("clause-generation", "Runtime/DatabaseBuiltins.cs",
              "machine.BuiltinCursor, (int)state, erase: false",
              "machine.BuiltinCursor, machine.Program.Generation, erase: false",
              "clause_view answer 2 expected removed, got kept."),
        Fault("utf16-order", "Runtime/TermOrder.cs",
              "unit >= 0xE000 ? unit - 0x800 : unit + 0x2000", "unit",
              "atom_order answer 1 expected scalars, got exhaustion."),
        # bagof/3 calls keysort/2 before the direct key_order query runs.
        Fault("unstable-keys", "Runtime/SortBuiltins.cs",
              "left.Position.CompareTo(right.Position)", "right.Position.CompareTo(left.Position)",
              "witness_groups answer 1 expected left, got unexpected."),
        Fault("binary-peek-position", "Runtime/PrologStream.cs",
              "position = BinaryStream.Position - (_binaryPeek >= 0 ? 1 : 0);",
              "position = BinaryStream.Position;",
              "binary_input answer 1 expected replayed, got exhaustion."),
        Fault("power-underflow", "Runtime/ArithmeticEvaluator.cs",
              "FloatResult(machine, Math.Pow(leftOperand, rightOperand), underflow: true)",
              "FloatResult(machine, Math.Pow(leftOperand, rightOperand))",
              "float_limits answer 2 expected underflow, got undefined."),
        VM_CUT,
        Fault("compiled-cut", "Runtime/Machine.cs", COMPILED_CUT,
              "_machine.CutTo(_machine._b);", CUT, True),
        Fault("compiler-condition", "Compiler/ClauseCompiler.cs",
              "_program.Emit(soft ? OpCode.SoftCut : OpCode.CutTo, slot);\n                CompileSequence(rung.",
              "_program.Emit(OpCode.SoftCut, slot);\n                CompileSequence(rung.", CONDITION),
        IL_CONDITION,
    ],
    PROGRAMS: [
        Fault("profile-flag", "Runtime/PrologFlagBuiltins.cs",
              "PrologLanguageMode.StrictIso ? IsoFlagCount : IsoFlagCount + 1;",
              "PrologLanguageMode.Modern ? IsoFlagCount : IsoFlagCount + 1;",
              "iso_profile_flags failed in user:verify/1."),
        Fault("empty-discontiguous", "Compiler/ProgramLoader.cs",
              "unit.Multifile.Concat(unit.Discontiguous)", "unit.Multifile",
              "iso_load_declarations failed in user:verify/0."),
        Fault("grammar-pushback", "Compiler/DcgTranslator.cs",
              "TryTranslateSemicontext(pushback, end, middle,", "TryTranslateSemicontext(pushback, middle, end,",
              "iso_grammar_preparation failed in grammar_client:verify/1."),
    ],
}


def generated_trace(host, fault):
    # One xUnit row per host. The child reports the complete ordered matrix even
    # when the first route fails. Include every unaffected route as well.
    lines = [f"System.InvalidOperationException : behavior/{host}"]
    for mode in MODES:
        for caller, provider in ((False, False), (True, True), (True, False), (False, True)):
            route = "-to-".join("compiled" if flag else "consulted" for flag in (caller, provider))
            symptom = fault.symptom_for(caller)
            suffix = "/" + symptom if symptom else ""
            lines.append(f"behavior/{mode}/{route}{suffix}")
    return "\n".join(lines)


def expected(method, fault=None):
    """Pin each theory row independently of test discovery, including unaffected routes."""
    rows = {}
    if method == PLC:
        for mode in ("strict-iso", "modern"):
            message = None
            if fault and (mode == "strict-iso" or not fault.strict_only):
                managed = "" if fault.native_only else fault.symptom
                message = (f"System.InvalidOperationException : plc/{mode} "
                           f"managed=[{managed}] nativeaot=[{fault.symptom}]")
            rows[f'{method}(mode: "{mode}")'] = message
        return rows
    if method == GENERATED:
        for native, host in ((False, "managed"), (True, "nativeaot")):
            affected = fault and (native or not fault.native_only)
            rows[f"{method}(nativeAot: {native})"] = generated_trace(host, fault) if affected else None
        return rows
    for mode in MODES:
        prefix = f"{method}(mode: {mode}"
        if method == BOUNDARY:
            rows[prefix + ")"] = f"{mode}/{fault.symptom} expected one answer followed by exhaustion, observed 0." if fault else None
        elif method == PROGRAMS:
            for compiled in (True, False):
                rows[f"{prefix}, compiled: {compiled})"] = (
                    f"System.InvalidOperationException : {mode}/{fault.symptom}" if fault else None
                )
        else:
            for caller in (True, False):
                for provider in (True, False):
                    name = f"{prefix}, compiledCaller: {caller}, compiledProvider: {provider})"
                    route = "-to-".join("compiled" if flag else "consulted" for flag in (caller, provider))
                    symptom = fault.symptom_for(caller) if fault else None
                    rows[name] = f"System.InvalidOperationException : behavior/{mode}/{route}/{symptom}" if symptom else None
    return rows


def classify(report, code, method, fault):
    xml = ET.parse(report)
    tests = xml.findall(".//test")
    wanted = expected(method, fault)
    if (len(tests) != len(wanted) or {t.get("name") for t in tests} != wanted.keys()
            or xml.findall(".//errors/error") or any(t.get("result") not in ("Pass", "Fail") for t in tests)):
        return "invalid"
    if all(t.get("result") == "Pass" for t in tests) and code == 0:
        return "survived" if fault else "passed"
    if not fault or code != 2:
        return "invalid"
    for test in tests:
        symptom = wanted[test.get("name")]
        if symptom is None:
            if test.get("result") != "Pass":
                return "invalid"
        elif test.get("result") != "Fail" or symptom != test.findtext("failure/message"):
            return "invalid"
    return "killed"


def snapshot(work):
    # Copy working files, including uncommitted edits. Never link to live sources or reuse binaries.
    for name in ("global.json", "Directory.Build.props", ".editorconfig", "DotProlog.slnx", "README.md"):
        shutil.copyfile(ROOT / name, work / name)
    for name in ("src", "tests", "samples"):
        shutil.copytree(ROOT / name, work / name, ignore=shutil.ignore_patterns("bin", "obj", "TestResults", "__pycache__"))


def run_tests(work, output, method, label, fault=None):
    command = ["dotnet", "test", "--project", PROJECTS[method], "-c", "Release", "--no-ansi",
               "--results-directory", str(output)]
    if not label.endswith("-baseline"):
        command.append("--no-restore")
    report = output / (label + ".xml")
    command.extend(["--", "--filter-method", method, "--report-xunit-xml", "--report-xunit-xml-filename", report.name])
    env = dict(os.environ, MSBUILDDISABLENODEREUSE="1", UseSharedCompilation="false")
    env.pop("DOTPROLOG_EVIDENCE_DIRECTORY", None)
    if method in (GENERATED, PLC):
        scratch = work / "runners"
        scratch.mkdir(exist_ok=True)
        env.update(DOTPROLOG_RUN_AOT_TESTS="1", TMPDIR=str(scratch))
        if method == GENERATED:
            env["DOTPROLOG_RUN_COMPILED_CONFORMANCE_TESTS"] = "1"
    with (output / (label + ".log")).open("w") as log:
        proc = subprocess.Popen(command, cwd=work, stdout=log, stderr=subprocess.STDOUT, env=env, start_new_session=True)
        try:
            code = proc.wait(timeout=600 if method in (GENERATED, PLC) else 180)
        except subprocess.TimeoutExpired:
            print(f"{label} timed out", file=log)
            return "invalid"
        finally:
            if proc.poll() is None:
                os.killpg(proc.pid, signal.SIGKILL)
                proc.wait()
    if not report.exists():
        return "invalid"
    try:
        return classify(report, code, method, fault)
    except ET.ParseError:
        return "invalid"


def digest(work, method, fault):
    assembly = "DotProlog." + fault.source.split("/")[0] + ".dll"
    if method == PLC:
        # The integration test starts plc with dotnet run in its default Debug
        # configuration. Check the compiler and dependencies that process uses.
        if assembly == "DotProlog.Compiler.Cli.dll":
            assembly = "plc.dll"
        path = work / "src/DotProlog.Compiler.Cli/bin/Debug/net10.0" / assembly
    else:
        path = work / Path(PROJECTS[method]).parent / "bin/Release/net10.0" / assembly
    return hashlib.sha256(path.read_bytes()).hexdigest()


def campaign(work, output, record, *, plan=None):
    if plan is None:
        plan = FAULTS
    for method, faults in plan.items():
        name = method.split(".")[-1]
        baseline = name + "-baseline"
        if record(baseline, run_tests(work, output, method, baseline)) != "passed":
            return
        clean = {f.name: digest(work, method, f) for f in faults}
        try:
            for fault in faults:
                path = work / "src" / ("DotProlog." + fault.source)
                original = path.read_text(encoding="utf-8")
                if original.count(fault.before) != 1:
                    raise ValueError(f"{fault.name} requires exactly one match in {fault.source}")
                try:
                    path.write_text(original.replace(fault.before, fault.after), encoding="utf-8")
                    status = run_tests(work, output, method, fault.name, fault)
                    if status != "invalid" and digest(work, method, fault) == clean[fault.name]:
                        print(f"{fault.name} did not change the test host assembly")
                        status = "invalid"
                    if record(fault.name, status) == "invalid":
                        return
                finally:
                    path.write_text(original, encoding="utf-8")
        finally:
            recovery = name + "-recovery"
            status = run_tests(work, output, method, recovery)
            if status == "passed" and any(digest(work, method, f) != clean[f.name] for f in faults):
                status = "invalid"
            record(recovery, status)
        if status != "passed":
            return


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--generated", action="store_true", help="Run generated C# on managed and NativeAOT hosts")
    group.add_argument("--plc", action="store_true", help="Run standalone plc output as IL and NativeAOT")
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts/mutations")
    args = parser.parse_args()
    if os.name != "posix":
        parser.error("Process-group cleanup requires a POSIX host")
    args.output.mkdir(parents=True, exist_ok=True)
    output = Path(tempfile.mkdtemp(prefix="run-", dir=args.output.resolve()))
    print(output, flush=True)
    results = {}
    plan = PLC_FAULTS if args.plc else GENERATED_FAULTS if args.generated else FAULTS
    summary = {"platform": platform.platform(), "sdk": subprocess.check_output(["dotnet", "--version"], text=True).strip(),
               "planned": [f.name for faults in plan.values() for f in faults], "results": results}

    def record(label, status):
        results[label] = status
        (output / "summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
        print(label, status, flush=True)
        return status

    with tempfile.TemporaryDirectory(prefix="dotprolog-mutations-") as directory:
        work = Path(directory)
        snapshot(work)
        campaign(work, output, record, plan=plan)
    if any(results.get(name) != "killed" for name in summary["planned"]) or "invalid" in results.values():
        raise SystemExit("Mutation checks failed. Inspect the logs and xUnit reports in " + str(output))


if __name__ == "__main__":
    main()
