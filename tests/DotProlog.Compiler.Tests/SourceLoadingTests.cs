using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// Loading source from files: what a program and a host see when a file cannot be read, what a
/// second load of the same file does, and that a file reached again through its own imports is
/// not loaded twice.
/// </summary>
public sealed class SourceLoadingTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("dotprolog-loading-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Write(string name, string text)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static void SkipOnWindows()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("File modes are a Unix concept.");
            return;
        }
    }

    private static void MakeUnreadable(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.None);
        }
    }

    private static void MakeReadable(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    // Inside a quoted atom a backslash starts an escape, and a Windows path has one between every two names.
    private static string Quote(string path) =>
        $"'{path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)}'";

    [Fact]
    public void ConsultingAnUnreadableFileIsACatchablePermissionError()
    {
        SkipOnWindows();
        var secret = Write("secret.pl", "p(1).\n");
        var importer = Write("importer.pl", $":- use_module({Quote(secret)}).\n");
        var dependent = Write("dependent.pl", $":- ensure_loaded({Quote(secret)}).\n");
        MakeUnreadable(secret);

        try
        {
            // The culprit is the path that was asked for, as it is for open/3,4.
            Assert.Equal(
                "ok",
                PrologTestHost.RunGoal(
                    $"catch(consult({Quote(secret)}), error(permission_error(open, source_sink, {Quote(secret)}), _), write(ok))"
                )
            );
            Assert.Equal(
                "ok",
                PrologTestHost.RunGoal(
                    $"catch(ensure_loaded({Quote(secret)}), error(permission_error(open, source_sink, {Quote(secret)}), _), write(ok))"
                )
            );
            Assert.Equal(
                "ok",
                PrologTestHost.RunGoal(
                    $"catch(consult({Quote(importer)}), error(permission_error(open, source_sink, {Quote(secret)}), _), write(ok))"
                )
            );

            using var engine = new PrologEngine();
            var error = Assert.Throws<PrologException>(() => engine.ConsultFile(secret));
            Assert.Contains("permission_error(open, source_sink", error.Message, StringComparison.Ordinal);

            // The file is not remembered as loaded, so making it readable lets it load.
            MakeReadable(secret);
            Assert.True(engine.ConsultFile(secret).Success);
            Assert.NotNull(engine.Query("p(X)").FirstOrDefault());
        }
        finally
        {
            MakeReadable(secret);
        }
    }

    [Fact]
    public void AnEnsureLoadedDirectiveThatCannotBeReadIsACatchableSyntaxError()
    {
        SkipOnWindows();
        var secret = Write("secret_dependency.pl", "p(1).\n");
        var dependent = Write("dependent.pl", $":- ensure_loaded({Quote(secret)}).\nq(1).\n");
        MakeUnreadable(secret);

        try
        {
            Assert.Equal(
                "caught",
                PrologTestHost.RunGoal($"catch(consult({Quote(dependent)}), error(syntax_error(_), _), write(caught))")
            );
        }
        finally
        {
            MakeReadable(secret);
        }
    }

    [Theory]
    [InlineData("", "domain_error(source_sink")]
    [InlineData("\0bad.pl", "domain_error(source_sink")]
    [InlineData("/nonexistent/directory/file.pl", "existence_error(source_sink")]
    public void APathAHostCannotLoadIsAPrologException(string path, string expected)
    {
        using var engine = new PrologEngine();

        var error = Assert.Throws<PrologException>(() => engine.ConsultFile(path));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
        Assert.True(error.HasBall);
    }

    [Fact]
    public void DeclaringAStaticProcedureDynamicIsALoadDiagnostic()
    {
        var file = Write("static.pl", ":- dynamic length/2.\n");

        using var engine = new PrologEngine();
        var loaded = engine.ConsultText(File.ReadAllText(file), file);
        Assert.False(loaded.Success);
        Assert.Equal("DPL1005", Assert.Single(loaded.Diagnostics).Id);

        Assert.Equal(
            "caught",
            PrologTestHost.RunGoal($"catch(consult({Quote(file)}), error(syntax_error(_), _), write(caught))")
        );
    }

    [Fact]
    public void DeclaringADynamicProcedureDynamicAgainKeepsItsClauses()
    {
        var file = Write("dynamic.pl", ":- dynamic p/1.\n");

        using var engine = new PrologEngine();
        Assert.True(engine.ConsultFile(file).Success);
        Assert.True(engine.Query("assertz(p(1))").Prove());
        Assert.True(engine.ConsultFile(file).Success);

        Assert.NotNull(engine.Query("p(1)").FirstOrDefault());
    }

    [Fact]
    public void LoadingAFileAgainReplacesTheDynamicClausesItAdded()
    {
        var file = Write("dynamic_clauses.pl", ":- dynamic p/1.\np(1).\n");
        var quoted = Quote(file);

        // A clause asserted by the program is not the file's, so a second load leaves it alone.
        Assert.Equal(
            "[2,1]",
            PrologTestHost.RunGoal($"consult({quoted}), assertz(p(2)), consult({quoted}), findall(X, p(X), L), write(L)")
        );
    }

    // The volume does not tell letter cases apart here, so a program may name a file either way.
    // The file is still the one file to the loader.
    [Fact]
    public void LoadingAFileAgainUnderAnotherLetterCaseReplacesTheDynamicClausesItAdded()
    {
        Assert.SkipUnless(
            CompiledSourceOrderTests.VolumeIgnoresCase(_directory),
            "This volume tells letter cases apart, so the two names are two files."
        );
        var file = Write("Dynamic_Clauses.pl", ":- dynamic p/1.\np(1).\n");
        var otherCase = Quote(Path.Combine(_directory, "DYNAMIC_CLAUSES.pl"));

        Assert.Equal(
            "[2,1]",
            PrologTestHost.RunGoal($"consult({Quote(file)}), assertz(p(2)), consult({otherCase}), findall(X, p(X), L), write(L)")
        );
    }

    [Fact]
    public void AFileNamedUnderAnotherLetterCaseIsNotLoadedAgain()
    {
        Assert.SkipUnless(
            CompiledSourceOrderTests.VolumeIgnoresCase(_directory),
            "This volume tells letter cases apart, so the two names are two files."
        );
        // A dynamic predicate shows a second load: its clauses accumulate where static ones are
        // replaced when a predicate is defined again, whatever file they came from.
        var file = Write("Counted.pl", ":- dynamic n/1.\nn(1).\nn(2).\n");
        var otherCase = Quote(Path.Combine(_directory, "counted.pl"));

        // ensure_loaded/1 recognizes the file it has already loaded.
        Assert.Equal(
            "[1,2]",
            PrologTestHost.RunGoal($"ensure_loaded({Quote(file)}), ensure_loaded({otherCase}), findall(X, n(X), L), write(L)")
        );
    }

    [Fact]
    public void AFileIncludedUnderAnotherLetterCaseIsTheSameFileToTheLoader()
    {
        Assert.SkipUnless(
            CompiledSourceOrderTests.VolumeIgnoresCase(_directory),
            "This volume tells letter cases apart, so the two names are two files."
        );
        Write("Part.pl", "part(1).\n");
        var main = Write("main.pl", ":- include('PART.pl').\n");

        using var engine = new PrologEngine();
        Assert.True(engine.ConsultFile(main).Success);

        // The include was read, and it is the same file to the loader as the one it names.
        Assert.Single(
            engine.SourcesRead,
            path => string.Equals(Path.GetFileName(path), "PART.pl", StringComparison.OrdinalIgnoreCase)
        );
        Assert.True(engine.WasIncluded(Path.Combine(_directory, "Part.pl")));
        Assert.True(engine.WasIncluded(Path.Combine(_directory, "part.pl")));
    }

    // A directory that is a symbolic link is another name for where it leads. A file reached
    // through it is the file it leads to.
    [Fact]
    public void AFileNamedThroughASymbolicLinkIsNotLoadedAgain()
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows(),
            "Creating a symbolic link needs a privilege Windows does not grant by default."
        );
        Directory.CreateDirectory(Path.Combine(_directory, "real"));
        var file = Write("real/Counted.pl", ":- dynamic n/1.\nn(1).\nn(2).\n");
        var alias = Path.Combine(_directory, "alias");
        File.CreateSymbolicLink(alias, Path.Combine(_directory, "real"));

        // A dynamic predicate shows a second load: its clauses accumulate.
        Assert.Equal(
            "[1,2]",
            PrologTestHost.RunGoal(
                $"ensure_loaded({Quote(file)}), ensure_loaded({Quote(Path.Combine(alias, "Counted.pl"))}), findall(X, n(X), L), write(L)"
            )
        );
    }

    [Fact]
    public void AFileThatImportsItsImporterIsLoadedOnce()
    {
        var first = Write("cycle_a.pl", ":- use_module(cycle_b).\n:- dynamic p/1.\np(1).\n");
        Write("cycle_b.pl", ":- module(cycle_b, []).\n:- use_module(cycle_a).\n");
        var quoted = Quote(first);

        Assert.Equal("[1]", PrologTestHost.RunGoal($"consult({quoted}), findall(X, p(X), L), write(L)"));

        using var engine = new PrologEngine();
        Assert.True(engine.ConsultFile(first).Success);
        Assert.Equal(".(1,[])", engine.Query("findall(X, p(X), L)").FirstOrDefault()!["L"].ToString());
    }

    [Fact]
    public void AFileThatEnsuresItsImporterIsLoadedOnce()
    {
        var first = Write("chain_a.pl", ":- ensure_loaded(chain_b).\n:- dynamic q/1.\nq(1).\n");
        Write("chain_b.pl", ":- ensure_loaded(chain_a).\n");

        Assert.Equal("[1]", PrologTestHost.RunGoal($"consult({Quote(first)}), findall(X, q(X), L), write(L)"));
    }

    [Fact]
    public void AModuleReachedAgainThroughItsOwnImportKeepsItsExports()
    {
        Write("exports_cycle_a.pl", ":- module(exports_cycle_a, [value/1]).\n:- use_module(exports_cycle_b).\nvalue(1).\n");
        Write("exports_cycle_b.pl", ":- module(exports_cycle_b, [other/1]).\n:- use_module(exports_cycle_a).\nother(2).\n");
        var root = Write("exports_cycle_root.pl", ":- use_module(exports_cycle_b).\n");

        using var engine = new PrologEngine();
        Assert.True(engine.ConsultFile(root).Success);

        Assert.NotNull(engine.Query("other(2)").FirstOrDefault());
        Assert.NotNull(engine.Query("exports_cycle_a:value(1)").FirstOrDefault());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void EnsureLoadedUsesTheEnteringQuoteConventionAndRestoresTheParent(PrologLanguageMode mode)
    {
        Write("child.pl", "child(\"ab\").\n:- set_prolog_flag(double_quotes, chars).\nlater(\"ab\").\n");
        var parent = Write("parent.pl", ":- set_prolog_flag(double_quotes, atom).\n:- ensure_loaded(child).\nafter(\"ab\").\n");
        using var engine = new PrologEngine(mode, new PrologFlagOverrides { DoubleQuotes = DoubleQuotesMode.Codes });

        Assert.True(engine.ConsultFile(parent).Success);
        Assert.True(engine.Query("child([97,98]), later([a,b]), after(ab), current_prolog_flag(double_quotes,codes)").Prove());
    }

    [Theory]
    [InlineData("use_module")]
    [InlineData("ensure_loaded")]
    public void ADoubleQuotesDirectiveDoesNotReachTheFilesItsUnitLoads(string directive)
    {
        Write("quoted_library.pl", ":- module(quoted_library, [g/1]).\ng(\"hi\").\n");
        Write("quoted_plain.pl", "h(\"hi\").\n");
        var library = directive == "use_module" ? "quoted_library" : "quoted_plain";
        var predicate = directive == "use_module" ? "g" : "h";
        var importer = Write("quoted_importer.pl", $":- set_prolog_flag(double_quotes, atom).\n:- {directive}({library}).\n");

        // Characters are the convention the program itself is in; the directive belongs to the
        // importing file alone.
        Assert.Equal(
            "[h,i]",
            PrologTestHost.RunGoal($"catch(consult({Quote(importer)}), E, (writeq(failed=E), fail)), {predicate}(X), writeq(X)")
        );
    }

    [Fact]
    public void AClauseTheCompilerRejectsFailsWhenCalled()
    {
        var tooMany = string.Join(",", Enumerable.Repeat("a", Machine.ArgumentRegisterCount + 2));
        var nextPredicate = Write("rejected_next.pl", $"greet(X) :- write(X), nl, f({tooMany}).\nleak :- write(ran_leak), nl.\n");
        var nextClause = Write("rejected_clause.pl", $"greet(X) :- f({tooMany}).\ngreet(X) :- write(second_clause), nl.\n");

        Assert.Equal(
            "1\nend",
            PrologTestHost.RunGoal(
                $"catch(consult({Quote(nextPredicate)}), _, true), ( catch(greet(1), _, true) ; true ), write(end)"
            )
        );
        // The rejected clause fails, so its valid sibling is tried next and nothing else runs.
        Assert.Equal(
            "second_clause\nend",
            PrologTestHost.RunGoal(
                $"catch(consult({Quote(nextClause)}), _, true), ( catch(greet(1), _, true) ; true ), write(end)"
            )
        );
    }

    [Fact]
    public void AnEmptyModuleNameIsALoadDiagnostic()
    {
        using var engine = new PrologEngine();

        var modern = engine.ConsultText(":- module('', []).\np(1).\n", "empty.pl");
        Assert.False(modern.Success);
        Assert.Equal("DPL1008", Assert.Single(modern.Diagnostics).Id);

        var iso = engine.ConsultText(":- module(''). :- end_module('').\np(1).\n", "empty_iso.pl");
        Assert.False(iso.Success);
        Assert.NotEmpty(iso.Diagnostics);
        Assert.All(iso.Diagnostics, diagnostic => Assert.Equal("DPL1008", diagnostic.Id));

        var file = Write("empty_module.pl", ":- module('', []).\n");
        Assert.Equal(
            "caught",
            PrologTestHost.RunGoal($"catch(consult({Quote(file)}), error(syntax_error(_), _), write(caught))")
        );
    }
}
