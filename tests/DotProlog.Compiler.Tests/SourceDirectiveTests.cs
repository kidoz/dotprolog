using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>ISO source-file directives whose behavior depends on their exact preparation point.</summary>
public sealed class SourceDirectiveTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("dotprolog-directives-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void IncludeSplicesClausesAtTheDirectivePosition()
    {
        Write(
            "included.pl",
            """
            included_fact(ok).
            :- op(600, xfx, likes).
            """
        );

        var main = Write(
            "main.pl",
            """
            before.
            :- include(included).
            alice likes prolog.
            :- initialization((before, included_fact(ok), alice likes prolog, write(ok))).
            """
        );

        Assert.Equal("ok", RunFile(main));
    }

    [Fact]
    public void IncludedCharacterConversionAffectsTheNextParentToken()
    {
        Write(
            "conversion.pl",
            """
            :- char_conversion(x, z).
            :- set_prolog_flag(char_conversion, on).
            """
        );

        var main = Write(
            "main.pl",
            """
            :- include(conversion).
            xray.
            :- initialization((zray, write(ok))).
            """
        );

        Assert.Equal("ok", RunFile(main));
    }

    [Fact]
    public void IncludeResolvesNestedPathsRelativeToTheIncludingFile()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "nested"));
        Write("leaf.pl", "leaf(ok).");
        Write("nested/middle.pl", ":- include('../leaf.pl').");
        var main = Write(
            "main.pl",
            """
            :- include('nested/middle.pl').
            :- initialization((leaf(ok), write(ok))).
            """
        );

        Assert.Equal("ok", RunFile(main));
    }

    [Fact]
    public void MissingIncludeProducesAStableDiagnostic()
    {
        using var engine = new PrologEngine();
        var main = Write("main.pl", ":- include(missing).");

        var loaded = engine.ConsultFile(main);

        Assert.Equal(CompilerDiagnosticIds.IncludeNotFound, Assert.Single(loaded.Diagnostics).Id);
    }

    [Fact]
    public void RecursiveIncludeProducesAStableDiagnostic()
    {
        var main = Write("main.pl", ":- include(main).");
        using var engine = new PrologEngine();

        var loaded = engine.ConsultFile(main);

        Assert.Equal(CompilerDiagnosticIds.IncludeCycle, Assert.Single(loaded.Diagnostics).Id);
    }

    [Fact]
    public void EnsureLoadedDirectiveLoadsOnceRelativeToItsSource()
    {
        Write("nested/dependency.pl", ":- initialization(write(dependency)).");
        var main = Write(
            "nested/main.pl",
            """
            :- ensure_loaded(dependency).
            :- ensure_loaded('./dependency.pl').
            :- initialization(write(main)).
            """
        );

        Assert.Equal("dependencymain", RunFile(main));
    }

    [Fact]
    public void RuntimeEnsureLoadedRemembersAPreviouslyConsultedFile()
    {
        var dependency = Write("dependency.pl", ":- initialization(write(dependency)).");
        var output = new StringWriter();
        using var engine = new PrologEngine { Output = output, Input = TextReader.Null };

        Assert.Empty(engine.ConsultFile(dependency).Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal(RunResult.Success, engine.RunGoal($"ensure_loaded('{QuotedAtomText(dependency)}')", out _));
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());

        Assert.Equal("dependency", output.ToString());
    }

    [Fact]
    public void MissingEnsureLoadedProducesAStableDiagnostic()
    {
        using var engine = new PrologEngine();
        var main = Write("main.pl", ":- ensure_loaded(missing).");

        var loaded = engine.ConsultFile(main);

        Assert.Equal(CompilerDiagnosticIds.EnsureLoadedNotFound, Assert.Single(loaded.Diagnostics).Id);
    }

    [Fact]
    public void MultifileCombinesStaticClausesAcrossSourceFiles()
    {
        Write(
            "first.pl",
            """
            :- multifile value/1.
            value(first).
            """
        );
        Write(
            "second.pl",
            """
            :- multifile value/1.
            value(second).
            """
        );
        var main = Write(
            "main.pl",
            """
            :- ensure_loaded(first).
            :- ensure_loaded(second).
            :- initialization((findall(X, value(X), Xs), write(Xs))).
            """
        );

        Assert.Equal("[first,second]", RunFile(main));
    }

    [Fact]
    public void StaticMultifilePredicatesRemainProtectedFromModification()
    {
        var main = Write(
            "main.pl",
            """
            :- multifile value/1.
            value(first).
            :- initialization(catch(assertz(value(second)), error(E, _), write(E))).
            """
        );

        Assert.Equal("permission_error(modify,static_procedure,value/1)", RunFile(main));
    }

    [Fact]
    public void ExportAliasTracksLaterMultifileClauses()
    {
        Write(
            "first.pl",
            """
            :- module(values, [value/1]).
            :- multifile value/1.
            value(first).
            """
        );
        Write(
            "second.pl",
            """
            :- module(values, [value/1]).
            :- multifile value/1.
            value(second).
            """
        );
        var main = Write(
            "main.pl",
            """
            :- use_module(first).
            :- ensure_loaded(second).
            :- initialization((findall(X, value(X), Xs), write(Xs))).
            """
        );

        Assert.Equal("[first,second]", RunFile(main));
    }

    [Fact]
    public void ExecutableDirectiveSeesOnlyClausesPreparedBeforeItsSourcePosition()
    {
        var output = new StringWriter();
        using var engine = new PrologEngine { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(
            """
            value(before).
            :- (findall(X, value(X), Xs), write(Xs)).
            value(after).
            :- initialization((findall(X, value(X), Xs), write(Xs))).
            """,
            "ordered.pl"
        );

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal("[before]", output.ToString());
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("[before][before,after]", output.ToString());
    }

    [Fact]
    public void DynamicClausesKeepSourceOrderAcrossAnExecutableDirective()
    {
        var output = PrologTestHost.Run(
            """
            :- dynamic value/1.
            value(before).
            :- assertz(value(directive)).
            value(after).
            :- initialization((findall(X, value(X), Xs), write(Xs))).
            """
        );

        Assert.Equal("[before,directive,after]", output);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    public void DynamicStoredRulesSurviveDirectiveFlushesAndRetraction(PrologLanguageMode mode)
    {
        var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output, Input = TextReader.Null };
        var loaded = engine.ConsultText(
            """
            :- dynamic(value/2).
            value(before, X) :- X = before.
            :- (clause(value(before, Y), B), B == (Y = before),
                retract((value(before, Z) :- Z = before)), assertz(value(directive, kept))).
            value(after, X) :- X = after.
            :- initialization((
                clause(value(after, A), Body), Body == (A = after),
                findall(pair(Tag, Value), value(Tag, Value), Values), write(Values)
            )).
            """ + "\n",
            "stored-rules.pl"
        );

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("[pair(directive,kept),pair(after,after)]", output.ToString());
    }

    [Fact]
    public void RuntimeConsultQueuesDirectivesUntilTheMachineReturns()
    {
        var dependency = Write(
            "dependency.pl",
            """
            loaded.
            :- write(directive).
            """
        );
        var output = new StringWriter();
        using var engine = new PrologEngine { Output = output, Input = TextReader.Null };

        Assert.Equal(RunResult.Success, engine.RunGoal($"consult('{QuotedAtomText(dependency)}')", out _));
        Assert.Equal("", output.ToString());
        Assert.Equal(RunResult.Success, engine.RunGoal("loaded", out _));
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("directive", output.ToString());
    }

    [Theory]
    [InlineData(":- discontiguous value.", CompilerDiagnosticIds.InvalidDiscontiguousDeclaration)]
    [InlineData(":- discontiguous value/ -1.", CompilerDiagnosticIds.InvalidDiscontiguousDeclaration)]
    [InlineData(":- multifile value.", CompilerDiagnosticIds.InvalidMultifileDeclaration)]
    [InlineData(":- multifile value/256.", CompilerDiagnosticIds.InvalidMultifileDeclaration)]
    [InlineData(":- dynamic value//(-1).", CompilerDiagnosticIds.InvalidDynamicDeclaration)]
    [InlineData(":- multifile value//(-1).", CompilerDiagnosticIds.InvalidMultifileDeclaration)]
    [InlineData(":- discontiguous value//(-1).", CompilerDiagnosticIds.InvalidDiscontiguousDeclaration)]
    public void PredicatePropertyDeclarationsValidateEveryIndicator(string source, string diagnosticId)
    {
        using var engine = new PrologEngine();

        var loaded = engine.ConsultText(source, "invalid.pl");

        Assert.Equal(diagnosticId, Assert.Single(loaded.Diagnostics).Id);
    }

    [Theory]
    [InlineData("multifile")]
    [InlineData("discontiguous")]
    public void DeclarationOnlyStaticProceduresExistButFail(string declaration)
    {
        using var engine = new PrologEngine();

        var loaded = engine.ConsultText($":- {declaration}(value/1).");

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Failure, engine.RunGoal("value(_)", out _));
        Assert.Equal(RunResult.Success, engine.RunGoal("current_predicate(value/1)", out _));
        Assert.Equal(
            RunResult.Success,
            engine.RunGoal("catch(assertz(value(now)), error(permission_error(modify,static_procedure,value/1), _), true)", out _)
        );
    }

    [Fact]
    public void MainInitializationWaitsForLaterSourceUnits()
    {
        var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };

        Assert.True(engine.ConsultText(":- initialization(write(main), main).", "first.pl").Success);
        Assert.True(engine.ConsultText(":- initialization(write(later)).", "second.pl").Success);
        Assert.Equal(RunResult.Halted, engine.RunPendingGoals());

        Assert.Equal("latermain", output.ToString());
    }

    [Fact]
    public void LastMainInitializationAcrossSourceUnitsWins()
    {
        var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };

        Assert.True(engine.ConsultText(":- initialization(write(first), main).", "first.pl").Success);
        Assert.True(engine.ConsultText(":- initialization(write(second), main).", "second.pl").Success);
        Assert.Equal(RunResult.Halted, engine.RunPendingGoals());

        Assert.Equal("second", output.ToString());
    }

    [Theory]
    [InlineData("include")]
    [InlineData("use_module")]
    [InlineData("ensure_loaded")]
    public void SourceChainBudgetAllowsSixtyFourEdges(string directive)
    {
        var main = WriteChain(Enumerable.Repeat(directive, PrologEngine.MaxSourceChainDepth).ToArray());
        using var engine = new PrologEngine { Output = TextWriter.Null };

        var loaded = engine.ConsultFile(main);

        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunGoal("leaf(ok)", out _));
    }

    [Theory]
    [InlineData("include", false)]
    [InlineData("use_module", false)]
    [InlineData("ensure_loaded", false)]
    [InlineData("include", true)]
    [InlineData("use_module", true)]
    [InlineData("ensure_loaded", true)]
    public void SourceChainBudgetReportsTheRejectingDirectiveAndRecovers(string directive, bool generated)
    {
        ArgumentNullException.ThrowIfNull(directive);
        var main = WriteChain(Enumerable.Repeat(directive, PrologEngine.MaxSourceChainDepth + 1).ToArray());
        using var engine = new PrologEngine { Output = TextWriter.Null };

        var loaded = generated
            ? engine.CompileForGeneratedCode(File.ReadAllText(main), main, _ => { }, [], [])
            : engine.ConsultFile(main);

        var diagnostic = Assert.Single(loaded.Diagnostics, item => item.Id == PrologEngine.SourceChainDepthExceeded);
        Assert.Equal(Path.Combine(_directory, $"source{PrologEngine.MaxSourceChainDepth}.pl"), diagnostic.FileName);
        var expectedStart = directive == "use_module" ? 3 : 4 + directive.Length;
        Assert.Equal(expectedStart, diagnostic.Span.Start);
        Assert.Equal(1, diagnostic.Span.Line);
        Assert.Equal(expectedStart + 1, diagnostic.Span.Column);

        Assert.True(engine.ConsultText("recovered.", "recovery.pl").Success);
        Assert.Equal(RunResult.Success, engine.RunGoal("recovered", out _));

        if (!generated && directive == "use_module")
        {
            Write($"source{PrologEngine.MaxSourceChainDepth}.pl", "leaf(ok).");
            var retried = engine.ConsultFile(main);
            Assert.True(retried.Success, string.Join("; ", retried.Diagnostics));
            Assert.Equal(RunResult.Success, engine.RunGoal("leaf(ok)", out _));
        }
    }

    [Fact]
    public void MixedSourceDependencyKindsShareOneDepthBudget()
    {
        string[] directives = [.. Enumerable.Range(0, PrologEngine.MaxSourceChainDepth + 1).Select(DependencyKind)];
        var main = WriteChain(directives);
        using var engine = new PrologEngine { Output = TextWriter.Null };

        var loaded = engine.ConsultFile(main);

        var diagnostic = Assert.Single(loaded.Diagnostics, item => item.Id == PrologEngine.SourceChainDepthExceeded);
        Assert.Equal(Path.Combine(_directory, $"source{PrologEngine.MaxSourceChainDepth}.pl"), diagnostic.FileName);
    }

    private static string DependencyKind(int index) =>
        (index % 3) switch
        {
            0 => "include",
            1 => "use_module",
            _ => "ensure_loaded",
        };

    private string WriteChain(string[] directives)
    {
        for (var index = 0; index <= directives.Length; index++)
        {
            Write($"source{index}.pl", index == directives.Length ? "leaf(ok)." : $":- {directives[index]}(source{index + 1}).");
        }

        return Path.Combine(_directory, "source0.pl");
    }

    /// <summary>Escapes a host path for use inside a single-quoted atom, where `\` starts an escape.</summary>
    private static string QuotedAtomText(string path) => path.Replace("\\", "\\\\", StringComparison.Ordinal);

    private string Write(string name, string source)
    {
        var path = Path.Combine(_directory, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, source);
        return path;
    }

    private static string RunFile(string path)
    {
        var output = new StringWriter();
        using var engine = new PrologEngine { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultFile(path);
        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        return output.ToString();
    }
}
