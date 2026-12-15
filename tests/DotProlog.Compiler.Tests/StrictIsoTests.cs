using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>The opt-in language mode that rejects implementation-specific language features.</summary>
public sealed class StrictIsoTests
{
    [Fact]
    public void StrictModeIsOptIn()
    {
        using var engine = new PrologEngine();

        Assert.Equal(PrologLanguageMode.Modern, engine.Program.LanguageMode);
        Assert.True(engine.ConsultText("p :- member(a, [a]).").Success);
    }

    [Fact]
    public void StrictModeAcceptsStandardPredicatesAndControls()
    {
        using var engine = StrictEngine();
        var loaded = engine.ConsultText(
            """
            values(L) :-
                findall(X, (X = 2 ; X = 1), Unsorted),
                once(sort(Unsorted, L)),
                atom_concat(dot, prolog, dotprolog).
            """ + "\n"
        );

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunGoal("values([1, 2])", out var diagnostics));
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void UnknownLanguageModeIsRejectedBeforeProgramCreation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PrologEngine((PrologLanguageMode)int.MaxValue));
    }

    [Fact]
    public void StrictModeTreatsAnUnreplacedLibraryExtensionNameAsUndefined()
    {
        using var engine = StrictEngine();

        var loaded = engine.ConsultText("p :- member(a, [a]).\n", "strict.pl");

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(
            RunResult.Success,
            engine.RunGoal("catch(p, error(existence_error(procedure, member/2), _), true)", out var diagnostics)
        );
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void StrictModeAllowsAUserDefinitionWithAnExtensionLibraryName()
    {
        using var engine = StrictEngine();
        var loaded = engine.ConsultText(
            """
            answer :- member(a, [a]).
            member(X, [X|_]).
            member(X, [_|Xs]) :- member(X, Xs).
            """ + "\n"
        );

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunGoal("answer", out _));
    }

    [Fact]
    public void StrictModeRejectsSoftCutAsAPartOneControlConstruct()
    {
        using var engine = StrictEngine();

        var loaded = engine.ConsultText("p :- '*->'(true, true).\n");

        var diagnostic = Assert.Single(loaded.Diagnostics);
        Assert.Equal(CompilerDiagnosticIds.StrictIsoViolation, diagnostic.Id);
        Assert.Contains("*->/2", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("p :- a := b.\n")]
    [InlineData("p :- $ true.\n")]
    [InlineData("p(X) :- X = (a '.' b).\n")]
    public void StrictModeDoesNotPredefineExtendedOperators(string source)
    {
        using var engine = StrictEngine();

        var loaded = engine.ConsultText(source, "strict.pl");

        Assert.False(loaded.Success);
        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.FileName == "strict.pl");
    }

    [Theory]
    [InlineData("p :- a := b.")]
    [InlineData("p :- $ true.")]
    [InlineData("p(X) :- X = (a '.' b).")]
    public void ModernModeKeepsItsPredefinedOperators(string source)
    {
        using var engine = new PrologEngine();

        var loaded = engine.ConsultText(source, "modern.pl");

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
    }

    [Fact]
    public void StrictModeAcceptsAStandardMetaPredicateDeclaration()
    {
        using var engine = StrictEngine();

        var loaded = engine.ConsultText(
            """
            :- module(meta_example).
            :- export(answer/0).
            :- metapredicate(twice(:)).
            :- end_module(meta_example).

            :- body(meta_example).
            twice(Goal) :- call(Goal), call(Goal).
            answer :- twice(true).
            :- end_body(meta_example).
            """ + "\n"
        );

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunGoal("meta_example:answer", out _));
    }

    [Fact]
    public void StrictModeAcceptsAStandardModuleImport()
    {
        var directory = Directory.CreateTempSubdirectory("dotprolog-strict-modules-").FullName;

        try
        {
            var library = Path.Combine(directory, "library.pl");
            var main = Path.Combine(directory, "main.pl");
            File.WriteAllText(
                library,
                ":- module(library).\n:- export(answer/1).\n:- end_module(library).\n"
                    + ":- body(library).\nanswer(42).\n:- end_body(library).\n"
            );
            File.WriteAllText(
                main,
                ":- module(main).\n:- export(result/1).\n:- end_module(main).\n"
                    + ":- body(main).\n:- import(library, answer/1).\nresult(X) :- answer(X).\n:- end_body(main).\n"
            );

            using var engine = StrictEngine();
            var libraryLoaded = engine.ConsultFile(library);
            var loaded = engine.ConsultFile(main);

            Assert.True(libraryLoaded.Success, string.Join("; ", libraryLoaded.Diagnostics));
            Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
            Assert.Equal(RunResult.Success, engine.RunGoal("main:result(42)", out _));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void StrictModeStillAcceptsAStandardModuleText()
    {
        using var engine = StrictEngine();

        var loaded = engine.ConsultText(
            """
            :- module(example).
            :- export(answer/1).
            :- end_module(example).

            :- body(example).
            answer(42).
            :- end_body(example).
            """ + "\n"
        );

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunGoal("example:answer(42)", out _));
        Assert.Equal(
            RunResult.Success,
            engine.RunGoal("catch(answer(42), error(existence_error(procedure, answer/1), _), true)", out _)
        );
    }

    [Fact]
    public void StrictModeAllowsResolvedHelpersBehindQualifiedCalls()
    {
        var output = new StringWriter();
        using var engine = StrictEngine();
        engine.Output = output;
        var loaded = engine.ConsultText(
            ":- module(m).\n:- end_module(m).\n:- body(m).\n:- end_body(m).\n",
            "resolved-helper-call.pl"
        );

        Assert.Empty(loaded.Diagnostics);
        Assert.True(engine.Query("m:write(ok), catch(m:clause(_, true), error(instantiation_error, _), true)").Prove());
        Assert.Equal("ok", output.ToString());
    }

    [Fact]
    public void StrictModeRejectsReservedInternalPredicateNamesInSource()
    {
        using var engine = StrictEngine();

        var definition = engine.ConsultText("'$private'(x).\n", "strict-private-definition.pl");
        var call = engine.ConsultText("p :- '$write'(user, x).\n", "strict-private-call.pl");
        var declaration = engine.ConsultText(":- dynamic('$other'/1).\n", "strict-private-declaration.pl");

        Assert.Contains(definition.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.StrictIsoViolation);
        Assert.Contains(call.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.StrictIsoViolation);
        Assert.Contains(declaration.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.StrictIsoViolation);
    }

    [Fact]
    public void StrictModeRejectsReservedInternalPredicateNamesAtRuntime()
    {
        using var engine = StrictEngine();
        Assert.True(engine.ConsultText("invoke(Goal) :- call(Goal).\n").Success);

        var output = new StringWriter();
        engine.Output = output;
        Assert.Equal(
            RunResult.Success,
            engine.RunGoal(
                "catch(invoke('$op'(user, 0, fx, name)), "
                    + "error(permission_error(access, implementation_specific_feature, '$op'/4), _), write(meta)), "
                    + "catch(assertz('$private'(x)), "
                    + "error(permission_error(modify, implementation_specific_feature, '$private'/1), _), write(assert)), "
                    + "catch(clause('$private'(_), _), "
                    + "error(permission_error(access, implementation_specific_feature, '$private'/1), _), write(clause))",
                out var diagnostics
            )
        );

        Assert.Empty(diagnostics);
        Assert.Equal("metaassertclause", output.ToString());
    }

    [Fact]
    public void StrictModeReportsAnExtensionNameInAHostTextualGoalAsUndefined()
    {
        using var engine = StrictEngine();

        Assert.Equal(
            RunResult.Success,
            engine.RunGoal("catch(member(a, [a]), error(existence_error(procedure, member/2), _), true)", out var diagnostics)
        );
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void StrictModeReportsARuntimeConstructedExtensionNameAsUndefined()
    {
        using var engine = StrictEngine();
        Assert.True(engine.ConsultText("invoke(Goal) :- call(Goal).\n").Success);

        Assert.Equal(
            RunResult.Success,
            engine.RunGoal(
                "catch(invoke(member(a, [a])), error(existence_error(procedure, member/2), _), true)",
                out var diagnostics
            )
        );
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void StrictModeRejectsExtensionArithmeticConstantsAndFunctors()
    {
        using var engine = StrictEngine();

        Assert.Equal(
            RunResult.Success,
            engine.RunGoal(
                "catch((_ is e), error(type_error(evaluable, e/0), _), true), "
                    + "catch((_ is integer(1.0)), error(type_error(evaluable, integer/1), _), true)",
                out var diagnostics
            )
        );
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void StrictPartThreeTreatsSoftCutAsANonTerminal()
    {
        using var engine = StrictEngine();
        var loaded = engine.ConsultText(
            """
            '*->'(_, _) --> [].
            rule --> '*->'({true}, {true}).
            """ + "\n"
        );

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunGoal("phrase(rule, [])", out _));
    }

    [Fact]
    public void StrictPartThreeTreatsRunTimeSoftCutAsANonTerminal()
    {
        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output };
        var loaded = engine.ConsultText(
            """
            '*->'(_, _, S, S).
            :- initialization(( Body = '*->'(left, right), phrase(Body, []), write(yes) )).
            """ + "\n"
        );

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("yes", output.ToString());
    }

    [Fact]
    public void StrictModeReadsEveryDoubleQuotesValue()
    {
        using var engine = StrictEngine();
        Assert.Equal(DoubleQuotesMode.Chars, engine.Program.InitialDoubleQuotes);

        var loaded = engine.ConsultText(
            """
            entering("ab").
            :- set_prolog_flag(double_quotes, chars).
            characters("ab").
            no_characters("").
            :- set_prolog_flag(double_quotes, atom).
            text("ab").
            no_text("").
            """ + "\n"
        );

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunGoal("entering([a, b])", out _));
        Assert.Equal(RunResult.Success, engine.RunGoal("characters([a, b])", out _));
        Assert.Equal(RunResult.Success, engine.RunGoal("no_characters([])", out _));
        Assert.Equal(RunResult.Success, engine.RunGoal("text(ab)", out _));
        Assert.Equal(RunResult.Success, engine.RunGoal("no_text('')", out _));

        // The unit left atom in force, so this also pins the load-unit scoping.
        Assert.Equal(RunResult.Success, engine.RunGoal("current_prolog_flag(double_quotes, chars)", out _));
    }

    [Fact]
    public void StrictModeAcceptsOnlyTheThreeDoubleQuotesValues()
    {
        using var engine = StrictEngine();

        Assert.Equal(
            RunResult.Success,
            engine.RunGoal(
                "set_prolog_flag(double_quotes, chars), set_prolog_flag(double_quotes, atom), "
                    + "set_prolog_flag(double_quotes, codes)",
                out _
            )
        );
        Assert.Equal(
            RunResult.Success,
            engine.RunGoal(
                "catch(set_prolog_flag(double_quotes, string), "
                    + "error(domain_error(flag_value, double_quotes+string), _), true)",
                out _
            )
        );
    }

    [Fact]
    public void StrictHostBindingReportsAPredefinedExtensionNameAsUndefined()
    {
        using var engine = StrictEngine();
        var host = new PrologHost(engine.Machine);

        var exception = Assert.Throws<PrologException>(() => host.Bind("member", 2));

        Assert.Contains("existence_error(procedure, member/2)", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("catch(call(msort([b,a], _)), error(existence_error(procedure,msort/2), _), true)")]
    [InlineData(
        "G =.. ['*->', true, true], catch(call(G), "
            + "error(permission_error(access,implementation_specific_feature,'*->'/2), _), true)"
    )]
    [InlineData("catch(call(length(_, _)), error(existence_error(procedure,length/2), _), true)")]
    public void StrictMetaControlCompilationErrorsAreCatchableWithoutRunningSubgoals(string goal)
    {
        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output };

        Assert.Equal(RunResult.Success, engine.RunGoal(goal, out var diagnostics));
        Assert.Empty(diagnostics);
        Assert.Equal("", output.ToString());
    }

    [Fact]
    public void StrictUndefinedExtensionNamesFollowTheUnknownFlagAndControlFlow()
    {
        using var engine = StrictEngine();

        Assert.Equal(RunResult.Failure, engine.RunGoal("call((fail, msort([b,a], _)))", out var diagnostics));
        Assert.Empty(diagnostics);
        Assert.Equal(
            RunResult.Success,
            engine.RunGoal(
                "set_prolog_flag(unknown, fail), (length(_, _) -> fail ; true), " + "set_prolog_flag(unknown, error)",
                out diagnostics
            )
        );
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void StrictExtensionNamesCanBeDynamicUserProcedures()
    {
        using var engine = StrictEngine();
        var loaded = engine.ConsultText(":- dynamic(length/2).\n", "dynamic-name.pl");

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(
            RunResult.Success,
            engine.RunGoal(
                "\\+ clause(length(_, _), _), "
                    + "assertz(length(a, b)), clause(length(a, b), true), "
                    + "retract(length(a, b)), \\+ clause(length(_, _), _), "
                    + "assertz(length(a, b)), retractall(length(_, _)), "
                    + "current_predicate(length/2), \\+ length(_, _), "
                    + "abolish(length/2), \\+ current_predicate(length/2)",
                out var diagnostics
            )
        );
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void StrictGrammarRulesMayUseExtensionPredicateNames()
    {
        using var engine = StrictEngine();
        var loaded = engine.ConsultText("member --> [a].\nsucc --> [b].\nbetween(X) --> [X].\n");

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunGoal("phrase(member, [a]), phrase(succ, [b]), phrase(between(c), [c])", out _));
    }

    [Theory]
    [InlineData(":- write(unexpected).\n")]
    [InlineData(":- initialization(true, after_load).\n")]
    [InlineData(":- table(p/0).\n")]
    public void StrictModeRejectsImplementationSpecificDirectives(string source)
    {
        using var engine = StrictEngine();

        var loaded = engine.ConsultText(source, "strict-directive.pl");

        Assert.False(loaded.Success);
        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.StrictIsoViolation);
    }

    [Theory]
    [InlineData("spacing(standard)")]
    [InlineData("spacing(next_argument)")]
    public void StrictModeRejectsTheModernSpacingWriteOption(string option)
    {
        using var engine = StrictEngine();

        Assert.Equal(
            RunResult.Success,
            engine.RunGoal(
                $"catch((write_term(f(a,b), [{option}]), fail), error(domain_error(write_option, {option}), _), true)",
                out var diagnostics
            )
        );
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void StrictModuleTextMayDefineAndExportExtensionNames()
    {
        using var engine = StrictEngine();
        var loaded = engine.ConsultText(
            """
            :- module(utilities).
            :- export(length/2).
            :- export(between/3).
            :- end_module(utilities).
            :- body(utilities).
            length([], 0).
            length([_|T], N) :- length(T, M), N is M + 1.
            between(L, _, L).
            :- end_body(utilities).
            """ + "\n"
        );

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunGoal("utilities:length([a,b], 2), utilities:between(1, 3, X), X = 1", out _));
    }

    private static PrologEngine StrictEngine() => new(PrologLanguageMode.StrictIso);
}
