using System.Globalization;
using System.Text;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>Runs the same bounded queries in the test host and the static generated executables.</summary>
internal static class SwiProgramRunner
{
    internal static string AnswerLine(string query, string[] answers) =>
        answers.Length == 0 ? query : $"{query} {string.Join(" ", answers)}";

    internal static IEnumerable<string[]> Run(
        PrologLanguageMode mode,
        string file,
        string source,
        Func<PrologEngine, int[]>? install,
        string[] queries,
        CancellationToken token
    )
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode)
        {
            Input = TextReader.Null,
            Output = output,
            Error = output,
        };
        engine.Machine.CancellationToken = deadline.Token;
        if (install == null)
            engine.ConsultOrThrow(source, file);
        else if (engine.RunInitializers(install(engine)) != RunResult.Success)
            throw new InvalidDataException($"Initialization failed for {mode}/{file}.");

        foreach (var query in queries)
        {
            deadline.Token.ThrowIfCancellationRequested();
            var target = engine.Program.Symbols.InternFunctor(query, 1);
            if (
                !engine.Program.IsDefined(target)
                || BytecodeProgram.IsCompiledTarget(engine.Program.EntryPointOf(target)) != (install != null)
            )
                throw new InvalidDataException(
                    $"Expected {(install == null ? "consulted" : "compiled")} {mode}/{file}/{query}/1."
                );
            // Probe once past the answer bound so a matching prefix cannot hide extra solutions.
            List<string> answers = [];
            try
            {
                foreach (var row in engine.Query($"{query}(X)").Solutions().Take(65))
                    answers.Add(Canonical(row["X"]));
            }
            catch (PrologException error) when (error.Ball != null)
            {
                // A thrown Prolog term survives unwinding in a detached buffer.
                // Host exceptions and diagnostics must still fail the test.
                var machine = engine.Machine;
                var origin = error.Ball.Materialize(machine);
                var ball = PrologValue.FromTerm(machine, machine.HeapAt(origin + error.BallRoot));
                answers.Add("!" + Canonical(ball));
            }
            if (output.GetStringBuilder().Length != 0)
                throw new InvalidDataException($"Unexpected output for {mode}/{file}/{query}: {output}");
            yield return answers.ToArray();
        }
    }

    // The generator uses only simple atoms, numbers and shallow acyclic
    // terms. Never compare engine-specific variable names or use the product writer.
    internal static string Canonical(PrologValue value)
    {
        var text = new StringBuilder();
        Dictionary<PrologVariable, char> names = [];
        Append(value);
        return text.ToString();

        void Append(PrologValue term)
        {
            switch (term)
            {
                case PrologInteger integer:
                    text.Append(integer.Value.ToString(CultureInfo.InvariantCulture));
                    break;
                case PrologBigInteger integer:
                    text.Append(integer.Value.ToString(CultureInfo.InvariantCulture));
                    break;
                case PrologFloat number when double.IsFinite(number.Value):
                    // Preserve the numeric type even for exact quotients such as 2.0.
                    var literal = number.Value.ToString("R", CultureInfo.InvariantCulture);
                    text.Append(literal);
                    if (!literal.Contains('.') && !literal.Contains('E'))
                        text.Append(".0");
                    break;
                case PrologVariable variable:
                    if (!names.TryGetValue(variable, out var name))
                    {
                        if (names.Count >= 26)
                            throw new InvalidDataException("Too many variables in a generated answer.");
                        names.Add(variable, name = (char)('A' + names.Count));
                    }
                    text.Append(name);
                    break;
                case PrologAtom { Name: "[]" }:
                    text.Append("[]");
                    break;
                case PrologAtom atom when Simple(atom.Name):
                    text.Append(atom.Name);
                    break;
                case PrologCompound { Name: ".", Arguments.Count: 2 }:
                    text.Append('[');
                    while (term is PrologCompound { Name: ".", Arguments: [var head, var tail] })
                    {
                        Append(head);
                        term = tail;
                        if (term is PrologCompound { Name: ".", Arguments.Count: 2 })
                            text.Append(',');
                    }
                    if (term is not PrologAtom { Name: "[]" })
                    {
                        text.Append('|');
                        Append(term);
                    }
                    text.Append(']');
                    break;
                case PrologCompound compound when Simple(compound.Name):
                    text.Append(compound.Name).Append('(');
                    for (var i = 0; i < compound.Arguments.Count; i++)
                    {
                        if (i != 0)
                            text.Append(',');
                        Append(compound.Arguments[i]);
                    }
                    text.Append(')');
                    break;
                default:
                    throw new InvalidDataException($"Unsupported generated term {term}.");
            }
        }

        static bool Simple(string name) =>
            name.Length > 0 && char.IsAsciiLetterLower(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
    }

    internal static void WriteCompiled(
        string suite,
        PrologLanguageMode mode,
        string file,
        string[] queries,
        Func<PrologEngine, int[]> install
    )
    {
#if NATIVE_CONFORMANCE_RUNNER
        const string host = "nativeaot";
#else
        const string host = "managed";
#endif
        var index = 0;
        foreach (var answers in Run(mode, file, "", install, queries, CancellationToken.None))
            Console.WriteLine($"{suite}/{host}/{mode}/{file} {AnswerLine(queries[index++], answers)}");
    }
}
