using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// Source may hold one long spine: a list, quoted text, a sequence of goals, a ladder of
/// if-then-elses. The reader bounds genuine nesting rather than the length of such a spine, so
/// every lint rule must follow it without a frame per link; a stack overflow would end the host
/// process, which for the linter is an editor.
/// </summary>
public sealed class SourceSpineLintTests
{
    // Far below the default thread stack, so a walk that recursed per link would overflow here.
    private const int SmallStackBytes = 512 * 1024;

    // Every opt-in rule, so that each one walks the spines.
    private static readonly string[] EveryRule =
    [
        LintDiagnosticIds.PossibleNonSteadfastClause,
        LintDiagnosticIds.PossibleNonTailRecursion,
        LintDiagnosticIds.PossibleMultifileCut,
        LintDiagnosticIds.PossibleRepeatWithoutCut,
        LintDiagnosticIds.PossibleFinalCut,
        LintDiagnosticIds.PossibleCatchAll,
        LintDiagnosticIds.PossibleMissingElse,
        LintDiagnosticIds.NonSnakeCasePredicate,
        LintDiagnosticIds.ExcessivePredicateArity,
        LintDiagnosticIds.ExcessiveSubgoalCount,
        LintDiagnosticIds.ConflictingImport,
        LintDiagnosticIds.LocalImportShadow,
        LintDiagnosticIds.BuiltinShadow,
    ];

    // Each finding asserted is one only a rule that reached the end of its spine can report.
    [Fact]
    public void EveryRuleFollowsLongSpinesToTheirEnd()
    {
        const int length = 20_000;
        var goals = string.Concat(Enumerable.Repeat("step, ", length));
        var rungs = string.Join(" ; ", Enumerable.Range(1, length).Select(i => $"X = {i} -> R = r{i}"));
        var indicators = string.Join(", ", Enumerable.Range(1, 2_000).Select(i => $"dyn{i}/1"));

        var source = $"table({List("a", length)}).\n";
        source += $"text(\"{new string('a', 50_000)}\").\n";
        source += $"g --> {string.Join(", ", Enumerable.Repeat("[a]", 2_000))}.\n";
        source += "step.\n";
        source += $":- dynamic([{indicators}]).\n";
        source += $"tail_recursive :- {goals}tail_recursive, step.\n";
        source += $"final_cut :- {goals}!.\n";
        source += $"missing_else :- {goals}(step -> true).\n";
        source += $"repeat_loop :- {goals}repeat.\n";
        source += $"catch_all :- {goals}catch(step, _E, true).\n";
        source += $"trivial_call :- table({List("b", length)}).\n";
        source += $"ladder(X, R) :- ({rungs} ; R = none).\n";

        var diagnostics = OnSmallStack(() => Lint(source));

        AssertCode(diagnostics, LintDiagnosticIds.PossibleNonTailRecursion);
        AssertCode(diagnostics, LintDiagnosticIds.PossibleFinalCut);
        AssertCode(diagnostics, LintDiagnosticIds.PossibleMissingElse);
        AssertCode(diagnostics, LintDiagnosticIds.PossibleRepeatWithoutCut);
        AssertCode(diagnostics, LintDiagnosticIds.PossibleCatchAll);
        AssertCode(diagnostics, LintDiagnosticIds.TrivialCallFailure);
        AssertCode(diagnostics, LintDiagnosticIds.ExcessiveSubgoalCount);
    }

    // The equality rules compare two ground lists argument by argument.
    [Fact]
    public void ComparingLongGroundListsDoesNotRecurse()
    {
        const int length = 20_000;
        var source = $"different :- x({List("a", length)}) = x({List("b", length)}).\n";

        var diagnostics = OnSmallStack(() => Lint(source));

        AssertCode(diagnostics, LintDiagnosticIds.AlwaysFalseGoal);
    }

    private static string List(string element, int length) => "[" + string.Join(",", Enumerable.Repeat(element, length)) + "]";

    private static IReadOnlyList<Diagnostic> Lint(string source)
    {
        var parsed = TermReader.ReadProgram(source, "spine.pl");
        var unit = new PrologLintSource("spine.pl", source, parsed.Clauses, DoubleQuotesMode.Chars, true);

        return PrologLinter.AnalyzeProgram([unit], new PrologLintOptions { EnabledRules = EveryRule });
    }

    private static void AssertCode(IReadOnlyList<Diagnostic> diagnostics, string code) =>
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == code);

    // An exception on the small-stack thread is handed back as the failure of the test; letting it
    // escape would end the test process instead.
    private static T OnSmallStack<T>(Func<T> action)
    {
        T result = default!;
        Exception? failure = null;
        var worker = new Thread(
            () =>
            {
                try
                {
                    result = action();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            },
            SmallStackBytes
        );
        worker.Start();
        worker.Join();

        Assert.Null(failure);
        return result;
    }
}
