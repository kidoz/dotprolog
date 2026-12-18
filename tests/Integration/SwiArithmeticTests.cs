using System.Globalization;
using System.Numerics;
using DotProlog.Runtime;
using static System.FormattableString;

namespace Integration.Tests;

public sealed partial class SwiDifferentialTests
{
    private sealed record ArithmeticCase(string Query, string Body, string[] Answers, bool Shared = true)
    {
        internal string Clause => $"{Query}(X) :- {Body}.\n";
        internal string Line => SwiProgramRunner.AnswerLine(Query, Answers);
    }

    private static ArithmeticCase[] ArithmeticCases(uint seed)
    {
        var next = SeedSequence(seed);
        List<ArithmeticCase> cases = [];
        var n = 1 + next(10000);
        var d = 2 + next(997);
        var r = 1 + next(d - 1);
        var wide = (BigInteger.One << (65 + next(128))) + n;
        var bigDivisor = (BigInteger.One << (60 + next(32))) + d;

        // Construct a dividend from its quotient and remainder. No reference
        // division is needed, even for a divisor larger than a tagged integer.
        foreach (var a in new[] { 1, -1 })
        foreach (var b in new[] { 1, -1 })
        {
            var signs = (a > 0 ? "p" : "n") + (b > 0 ? "p" : "n");
            Division("small_" + signs, a, b, n, d, r);
            Division("wide_" + signs, a, b, wide, bigDivisor, r);
        }
        Division("exact", -1, 1, wide, d, 0);
        Division("proper_fraction", -1, 1, 0, d, r);

        var limit = BigInteger.One << 59;
        Integer("carry", $"{limit - 1} + {n}", limit - 1 + n);
        Integer("borrow", $"{-limit} - {n}", -limit - n);
        Integer("negate", $"-({-limit})", limit);
        Integer("quotient", $"{-limit} // (-1)", limit);
        Integer("product", $"{limit - n} * {limit - d}", (limit - n) * (limit - d));
        Integer("demote", $"({wide} + {n}) - {wide}", n);
        cases.Add(new("dp_demote_identity", Invariant($"Y is {wide} - {wide - n}, Y == {n}, X = yes"), ["yes"]));
        var exponent = 64 + next(128);
        Integer("power", $"2 ^ {exponent}", BigInteger.One << exponent);
        Integer("shift", $"({wide} << {d % 64 + 1}) + {r}", (wide << (d % 64 + 1)) + r);
        Integer("maximum", $"max({wide}, {wide + 1})", wide + 1);

        // These halves and quarters have exact binary representations.
        var half = Invariant($"{n}.5");
        cases.Add(new("dp_half", Invariant($"X is {2 * n + 1} / 2"), [half]));
        cases.Add(new("dp_quarter", Invariant($"X is -{half} * 0.5"), [Invariant($"{-(2 * n + 1) / 4.0}")]));
        // SWI can return an integer for an exact division of two integers.
        cases.Add(new("dp_integral_float", Invariant($"X is {2 * n} / 2"), [Invariant($"{n}.0")], Shared: false));
        Compare("less", Invariant($"{n}"), half, -1);
        Compare("same", Invariant($"{n}.0"), Invariant($"{n}"), 0);
        Compare("greater", Invariant($"-{n}.25"), $"-{half}", 1);
        Compare("adjacent", "1.0000000000000002", "1.0", 1);
        Compare("precise", Invariant($"{wide}"), Invariant($"{wide + 1}"), -1);

        const string zero = "evaluation_error(zero_divisor)";
        Error("zero_trunc", $"{n} // 0", zero);
        Error("zero_floor", $"{wide} div 0", zero);
        Error("zero_mod", $"{wide} mod 0", zero);
        Error("zero_rem", $"{n} rem 0", zero);
        Error("zero_float", $"{half} / 0.0", zero);
        Error("overflow", $"1.0e308 * {d}", "evaluation_error(float_overflow)");
        Error("undefined", $"sqrt(-{n})", "evaluation_error(undefined)");
        Error("integer_required", $"{half} // {d}", $"type_error(integer,{half})");
        Error("unbound", $"_ + {n}", "instantiation_error");
        Integer("recovery", $"{n} + {d}", n + d);
        return [.. cases];

        void Integer(string name, FormattableString expression, BigInteger expected) =>
            cases.Add(new("dp_" + name, "X is " + Invariant(expression), [expected.ToString(CultureInfo.InvariantCulture)]));

        void Division(string name, int a, int b, BigInteger quotient, BigInteger divisor, int remainder)
        {
            var left = a * (quotient * divisor + remainder);
            var right = b * divisor;
            var trunc = a * b * quotient;
            var adjust = a != b && remainder != 0;
            Integer(name + "_trunc", $"{left} // ({right})", trunc);
            Integer(name + "_rem", $"{left} rem ({right})", a * remainder);
            Integer(name + "_floor", $"{left} div ({right})", adjust ? trunc - 1 : trunc);
            Integer(name + "_mod", $"{left} mod ({right})", a * remainder + (adjust ? right : 0));
        }

        void Compare(string name, string left, string right, int order)
        {
            Check("eq", "=:=", order == 0);
            Check("ne", @"=\=", order != 0);
            Check("lt", "<", order < 0);
            Check("le", "=<", order <= 0);
            Check("gt", ">", order > 0);
            Check("ge", ">=", order >= 0);

            void Check(string suffix, string op, bool succeeds) =>
                cases.Add(new($"dp_{name}_{suffix}", $"{left} {op} {right}, X = yes", succeeds ? ["yes"] : []));
        }

        void Error(string name, FormattableString expression, string formal) =>
            cases.Add(
                new("dp_" + name, $"catch(X is {Invariant(expression)}, error(E,_), X = caught(E))", [$"caught({formal})"])
            );
    }

    [Theory]
    [MemberData(nameof(GeneratedSeeds))]
    public void SeededArithmeticMatchesModel(uint seed) =>
        VerifiedArithmetic(
            seed,
            Environment.GetEnvironmentVariable("DOTPROLOG_SWI_REPORT_DIRECTORY"),
            TestContext.Current.CancellationToken
        );

    internal static ReplayProgram VerifiedArithmetic(uint seed, string? report, CancellationToken token)
    {
        var cases = ArithmeticCases(seed);
        Assert.Equal(93, cases.Length);
        var queries = cases.Select(item => item.Query).ToArray();
        Assert.Distinct(queries);
        var expected = cases.Select(item => item.Answers).ToArray();
        var source = string.Concat(cases.Select(item => item.Clause));
        var id = $"arithmetic-{seed}";
        if (!string.IsNullOrEmpty(report))
        {
            Directory.CreateDirectory(report);
            File.WriteAllText(Path.Combine(report, id + ".pl"), source);
            File.WriteAllLines(Path.Combine(report, id + "-model.txt"), cases.Select(item => item.Line));
        }
        foreach (var mode in new[] { PrologLanguageMode.StrictIso, PrologLanguageMode.Modern })
        foreach (var compiled in new[] { false, true })
        {
            var route = new GeneratedRoute(seed, mode, compiled);
            var trace = string.IsNullOrEmpty(report) ? null : Path.Combine(report, $"{id}-{route.Name}.txt");
            var mismatch = CheckProgram(route, source, queries, expected, trace, token);
            if (mismatch != null)
            {
                var item = cases.Single(item => item.Query == mismatch.Query);
                throw new InvalidOperationException(
                    $"Seed {seed} {route.Name}/{item.Query} expected [{string.Join(",", mismatch.Expected)}], got [{string.Join(",", mismatch.Actual)}].\n{item.Clause}"
                );
            }
        }
        return new(id + ".pl", source, queries, expected);
    }

    [Theory]
    [MemberData(nameof(GeneratedSeeds))]
    public async Task SeededArithmeticMatchesSwi(uint seed)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(OptInVariable) == "1",
            $"Set {OptInVariable}=1 for SWI comparisons."
        );
        var swipl = FindSwipl();
        Assert.SkipWhen(swipl is null, "swipl was not found on PATH.");
        var cases = ArithmeticCases(seed).Where(item => item.Shared).ToArray();
        Assert.Equal(92, cases.Length);
        var directory = Directory.CreateTempSubdirectory("dotprolog-arithmetic-");
        try
        {
            var token = TestContext.Current.CancellationToken;
            var id = $"arithmetic-{seed}";
            var file = id + ".pl";
            var source = string.Concat(cases.Select(item => item.Clause));
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, file), source, token);
            var (exit, log) = await RunGeneratedSwi(
                swipl!,
                directory.FullName,
                file,
                cases.Select(item => item.Query).ToArray(),
                TimeSpan.FromSeconds(15)
            );
            if (Environment.GetEnvironmentVariable("DOTPROLOG_SWI_REPORT_DIRECTORY") is { Length: > 0 } report)
            {
                Directory.CreateDirectory(report);
                await File.WriteAllTextAsync(Path.Combine(report, id + "-swi.txt"), log, token);
            }
            Assert.True(exit == 0, $"SWI failed for {id}. {log}");
            var lines = log.ReplaceLineEndings("\n").Split('\n');
            Assert.True(lines.Length == cases.Length + 1 && lines[^1].Length == 0, $"Invalid SWI trace for {id}. {log}");
            for (var i = 0; i < cases.Length; i++)
                Assert.True(
                    lines[i] == cases[i].Line,
                    $"SWI seed {seed} expected {cases[i].Line}, got {lines[i]}.\n{cases[i].Clause}"
                );
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
