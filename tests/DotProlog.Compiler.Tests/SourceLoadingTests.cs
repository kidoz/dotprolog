using System.Text;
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

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    [InlineData("utf-32")]
    [InlineData("utf-32BE")]
    public void FileReloadDecodesTheEntireSourceAndSeesSameSizeChanges(string encodingName)
    {
        var encoding = Encoding.GetEncoding(encodingName);
        var path = Path.Combine(_directory, "encoded.pl");
        var prefix = "%" + new string('x', 55_000) + "\n";
        File.WriteAllText(path, prefix + "item('café🌙').", encoding);
        var stamp = File.GetLastWriteTimeUtc(path);
        using var engine = new PrologEngine();
        Assert.True(engine.ConsultFile(path).Success);
        Assert.True(engine.ConsultFile(path).Success);
        Assert.True(engine.Query("item('café🌙')").Prove());

        File.WriteAllText(path, prefix + "item('café🌞').", encoding);
        File.SetLastWriteTimeUtc(path, stamp);
        Assert.True(engine.ConsultFile(path).Success);
        Assert.True(engine.Query("findall(X,item(X),['café🌞'])").Prove());
    }

    [Theory]
    [InlineData(32767)]
    [InlineData(32768)]
    [InlineData(65535)]
    [InlineData(65536)]
    [InlineData(65537)]
    [InlineData(1048576)]
    [InlineData(1048577)]
    public void FileLoadPreservesTheLastCharacterAndRejectsAnInvalidReplacement(int length)
    {
        using var engine = new PrologEngine();
        var source = "kept.".PadLeft(length);
        var path = Write("boundary.pl", source);
        Assert.True(engine.ConsultFile(path).Success);

        File.WriteAllText(path, source[..^1] + "(");
        Assert.False(engine.ConsultFile(path).Success);
        Assert.True(engine.Query("kept").Prove());
    }

    [Fact]
    public void RepeatedLargeFilesStillRunDirectivesAndCheckForDeletion()
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        var path = Write("repeated.pl", ":- write(loaded).\nready.".PadLeft(55_000));
        Assert.True(engine.ConsultFile(path).Success);
        Assert.True(engine.ConsultFile(path).Success);
        Assert.Equal("loadedloaded", output.ToString());

        File.Delete(path);
        var error = Assert.Throws<PrologException>(() => engine.ConsultFile(path));
        Assert.Contains("existence_error(source_sink", error.Message, StringComparison.Ordinal);
        Assert.True(engine.Query("ready").Prove());
    }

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

            // A replacement is checked in isolation, but its error is caught by the caller.
            engine.ConsultOrThrow("original(old).", importer);
            Assert.True(
                engine
                    .Query(
                        $"catch((consult({Quote(importer)}),fail),error(permission_error(open,source_sink,{Quote(secret)}),_),true)"
                    )
                    .Prove()
            );
            Assert.True(engine.Query("original(old)").Prove());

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
    public void ConsecutiveDirectivesSeeEachClauseOnceAsGroupsGrow()
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        const string source = """
            :- dynamic(entry/1).
            :- multifile(part/1).
            :- write(start).
            item(a). entry(a). part(a).
            item(b). entry(b). part(b).
            :- (findall(X, item(X), L), write(L)).
            :- (findall(X, entry(X), L), write(L)).
            item(c). entry(c). part(c).
            :- (findall(X, part(X), L), write(L)).
            item(d). entry(d). part(d).
            item(e). entry(e). part(e).
            :- (findall(X, item(X), L), write(L)).

            """;

        for (var i = 0; i < 2; i++)
        {
            output.GetStringBuilder().Clear();
            engine.ConsultOrThrow(source, "growing.pl");
            Assert.Equal("start[a,b][a,b][a,b,c][a,b,c,d,e]", output.ToString());
            Assert.True(engine.Query("findall(X, entry(X), [a,b,c,d,e])").Prove());
            Assert.True(engine.Query("findall(X, part(X), [a,b,c,d,e])").Prove());
        }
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
    public void DirectivesPublishOnlyNewDynamicAndMultifileClausesOnLoadAndReload()
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        engine.ConsultOrThrow(":- multifile(part/1). part(other).", "other.pl");
        const string source = """
            :- dynamic(entry/1).
            :- multifile(part/1).
            item(a). entry(a). part(a).
            :- (findall(X, entry(X), A), write(A), findall(X, part(X), B), write(B)).
            item(b). entry(b). part(b).
            :- (findall(X, item(X), C), write(C), findall(X, entry(X), D), write(D), findall(X, part(X), E), write(E)).
            item(c). entry(c). part(c).
            """;

        for (var i = 0; i < 2; i++)
        {
            output.GetStringBuilder().Clear();
            engine.ConsultOrThrow(source, "batches.pl");
            Assert.Equal("[a][other,a][a,b][a,b][other,a,b]", output.ToString());
            Assert.True(engine.Query("findall(X, item(X), [a,b,c])").Prove());
            Assert.True(engine.Query("findall(X, entry(X), [a,b,c])").Prove());
            Assert.True(engine.Query("findall(X, part(X), [other,a,b,c])").Prove());
        }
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

    [Theory]
    [InlineData("throw(interrupted)", false)]
    [InlineData("halt(17)", true)]
    public void ReconsultInterruptedDirectiveKeepsPublishedClausesUntilRepair(string stop, bool halt)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        const string file = "interrupted.pl";
        const string declarations = ":- dynamic(entry/1). :- multifile(part/1). ";
        engine.ConsultOrThrow(declarations + "item(old). entry(old). part(old). untouched(old).", file);
        engine.ConsultOrThrow(":- multifile(part/1). part(other).", "other.pl");
        var replacement =
            declarations
            + $$"""
                item(prefix). entry(prefix). part(prefix). added(prefix).
                :- initialization(write(incomplete)).
                :- (item(X), write(X), assertz(entry(effect)), {{stop}}).
                item(after). untouched(after).
                :- write(late).
                """;
        if (halt)
        {
            Assert.True(engine.ConsultText(replacement, file).Success);
            Assert.Equal(RunResult.Halted, engine.RunPendingGoals());
            Assert.Equal(17, engine.Machine.ExitCode);
        }
        else
        {
            var error = Assert.Throws<PrologException>(() => engine.ConsultText(replacement, file));
            Assert.True(error.HasBall);
            Assert.Contains("interrupted", error.Message, StringComparison.Ordinal);
        }
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("prefix", output.ToString());
        Assert.True(engine.Query("findall(X,item(X),[prefix]), added(prefix), untouched(old)").Prove());
        Assert.True(engine.Query("findall(X,entry(X),[prefix,effect]), findall(X,part(X),[other,prefix])").Prove());

        engine.ConsultOrThrow(declarations + "fixed. :- initialization(write(repaired)).", file);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("prefixrepaired", output.ToString());
        Assert.True(
            engine
                .Query("fixed, \\+ current_predicate(item/1), \\+ current_predicate(added/1), \\+ current_predicate(untouched/1)")
                .Prove()
        );
        Assert.True(engine.Query("findall(X,entry(X),[effect]), findall(X,part(X),[other])").Prove());
    }

    [Fact]
    public void ReconsultOrdinaryFailureWarnsAndCompletesTheReplacement()
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        engine.ConsultOrThrow("p(old). removed.", "warning.pl");
        engine.ConsultOrThrow("p(a). :- (write(before),fail). p(b). :- initialization(write(done)).", "warning.pl");
        Assert.Equal("beforeWarning: directive failed.\n", output.ToString());
        Assert.True(engine.Query("findall(X,p(X),[a,b]), \\+ current_predicate(removed/0)").Prove());
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("beforeWarning: directive failed.\ndone", output.ToString());
    }

    [Fact]
    public void ReconsultHaltStopsLaterModuleBodiesAndPreservesExitCode()
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        const string file = "bodies.pl";
        engine.ConsultOrThrow(":- module(store). :- end_module(store).", "interface.pl");
        engine.ConsultOrThrow(":- body(store). word(old). :- end_body(store).", file);
        engine.ConsultOrThrow(
            """
            :- body(store). word(prefix). :- halt(23). :- end_body(store).
            :- body(store). word(late). :- write(late). :- end_body(store).
            """,
            file
        );
        Assert.Equal(RunResult.Halted, engine.RunPendingGoals());
        Assert.Equal(23, engine.Machine.ExitCode);
        Assert.Equal("", output.ToString());
        Assert.True(engine.Query("findall(X,store:word(X),[prefix])").Prove());
        engine.ConsultOrThrow(":- body(store). word(fixed). :- end_body(store).", file);
        Assert.True(engine.Query("findall(X,store:word(X),[fixed])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern, "throw(stopped)")]
    [InlineData(PrologLanguageMode.StrictIso, "throw(stopped)")]
    [InlineData(PrologLanguageMode.Modern, "halt(19)")]
    [InlineData(PrologLanguageMode.StrictIso, "halt(19)")]
    public void ReconsultInterruptedInitializationDoesNotRunStaleGoalsOnRetry(PrologLanguageMode mode, string stop)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };
        const string file = "initialization.pl";
        engine.ConsultOrThrow("p(old).\n", file);
        engine.ConsultOrThrow($"p(new). :- initialization((write(start),{stop})). :- initialization(write(stale)).\n", file);
        Assert.Equal("", output.ToString());
        if (stop == "throw(stopped)")
        {
            var error = Assert.Throws<PrologException>(() => engine.RunPendingGoals());
            Assert.Contains("stopped", error.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(RunResult.Halted, engine.RunPendingGoals());
            Assert.Equal(19, engine.Machine.ExitCode);
        }
        Assert.True(engine.Query("findall(X,p(X),[new])").Prove());
        engine.ConsultOrThrow("p(fixed). :- initialization(write(done)).\n", file);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("startdone", output.ToString());
        Assert.True(engine.Query("findall(X,p(X),[fixed])").Prove());
    }

    [Theory]
    [InlineData("ensure_loaded", "")]
    [InlineData("use_module", ":- module(provider,[ready/0]). ")]
    public void ReconsultDependencyHaltStopsParentAndRetriesDependency(string load, string header)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        var file = Write("parent.pl", "old.\n");
        Assert.True(engine.ConsultFile(file).Success);
        Write("provider.pl", header + ":- halt(24). ready.\n");
        Write("parent.pl", $":- {load}(provider). :- write(late). after.\n");
        Assert.True(engine.ConsultFile(file).Success);
        Assert.Equal(RunResult.Halted, engine.RunPendingGoals());
        Assert.Equal(24, engine.Machine.ExitCode);
        Assert.Equal("", output.ToString());
        Assert.True(engine.Query("old, \\+ current_predicate(after/0)").Prove());

        Write("provider.pl", header + "ready. :- write(loaded).\n");
        Assert.True(engine.ConsultFile(file).Success);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("loadedlate", output.ToString());
        Assert.True(engine.Query("after, ready, \\+ current_predicate(old/0)").Prove());
    }

    [Fact]
    public void ReconsultThrowFromEnsuredFileStopsParentAndRetainsTheOriginalError()
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        var file = Write("parent.pl", "old.\n");
        Assert.True(engine.ConsultFile(file).Success);
        Write("provider.pl", ":- throw(provider_error).\n");
        Write("parent.pl", "before. :- ensure_loaded(provider). :- write(late). after.\n");
        var error = Assert.Throws<PrologException>(() => engine.ConsultFile(file));
        Assert.True(error.HasBall);
        Assert.Contains("provider_error", error.Message, StringComparison.Ordinal);
        Assert.Equal("", output.ToString());
        Assert.True(engine.Query("old, before, \\+ current_predicate(after/0)").Prove());

        Write("provider.pl", "ready.\n");
        Write("parent.pl", ":- ensure_loaded(provider). after.\n");
        Assert.True(engine.ConsultFile(file).Success);
        Assert.True(engine.Query("after, ready, \\+ current_predicate(old/0), \\+ current_predicate(before/0)").Prove());
    }

    [Fact]
    public void ReconsultQueuedThrowDoesNotResumeLaterDirectivesOrMainOnRetry()
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        var path = Write("queued.pl", "p(old).\n");
        var consult = $"consult({Quote(path)})";
        Assert.True(engine.Query(consult).Prove());
        Write(
            "queued.pl",
            """
            p(new).
            :- throw(stopped).
            :- write(late).
            :- initialization(write(stale)).
            :- initialization(write(main), main).
            """
        );
        Assert.True(engine.Query(consult).Prove());
        Assert.True(engine.Query("findall(X,p(X),[new])").Prove());
        var error = Assert.Throws<PrologException>(() => engine.RunPendingGoals());
        Assert.Contains("stopped", error.Message, StringComparison.Ordinal);

        Write("queued.pl", "p(fixed). :- write(done).\n");
        Assert.True(engine.Query(consult).Prove());
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("done", output.ToString());
        Assert.True(engine.Query("findall(X,p(X),[fixed])").Prove());
    }

    [Fact]
    public void ReconsultChecksTheWholeFileBeforeRunningDirectives()
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        engine.ConsultOrThrow("p(old). :- initialization(write(original)).\n", "rules.pl");
        const string replacement = """
            p(first).
            :- (findall(X,p(X),Xs),write(Xs)).
            p(second).
            :- initialization(write(repaired)).

            """;
        var args = string.Join(",", Enumerable.Repeat("_", Machine.ArgumentRegisterCount));
        var rejected = engine.ConsultText(replacement + $"invalid :- too_many({args}).\n", "rules.pl");
        Assert.Contains(rejected.Diagnostics, d => d.Id == CompilerDiagnosticIds.ArityTooLarge);
        Assert.Empty(rejected.DirectiveAddresses);
        Assert.Empty(rejected.InitializationAddresses);
        Assert.True(engine.Query("findall(X,p(X),[old])").Prove());
        Assert.False(engine.Query("current_predicate(invalid/0)").Prove());
        Assert.Equal("", output.ToString());
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("original", output.ToString());

        engine.ConsultOrThrow(replacement, "rules.pl");
        Assert.Equal("original[first]", output.ToString());
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("original[first]repaired", output.ToString());
        Assert.True(engine.Query("findall(X,p(X),[first,second])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultGrowsTheValidationHeapWithoutUsingTheLiveHeap(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        const string declaration = ":- dynamic(entry/2). ";
        engine.ConsultOrThrow(declaration + "entry(old, []).\n", "entries.pl");

        // The dynamic clause is copied before the final rule fails to compile.
        // Only the private validation heap has room to grow during this attempt.
        engine.Limits = new MachineLimits { MaxHeapCells = 128 };
        var items = string.Join(",", Enumerable.Repeat("a", 2048));
        var replacement = declaration + $"entry(X, [X,{items}]). :- initialization(true). ";
        var args = string.Join(",", Enumerable.Repeat("_", Machine.ArgumentRegisterCount));
        var rejected = engine.ConsultText(replacement + $"invalid :- too_many({args}).\n", "entries.pl");
        Assert.Contains(rejected.Diagnostics, d => d.Id == CompilerDiagnosticIds.ArityTooLarge);
        Assert.Empty(rejected.InitializationAddresses);
        Assert.True(engine.Query("findall(X, entry(X, _), [old])").Prove());

        engine.Limits = MachineLimits.None;
        engine.ConsultOrThrow(replacement, "entries.pl");
        Assert.True(engine.Query(@"retract(entry(key, [First|_])), First == key, \+ entry(_, _)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultCanGrowPrivateSymbolTablesWithoutPublishingRejectedNames(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow("pick(old).\n", "rules.pl");

        // Grow both name and functor tables before the final clause fails.
        var replacement =
            string.Concat(Enumerable.Range(1, 1200).Select(i => $"item_{i}(value_{i}).\n"))
            + "pick(X) :- item_1(X).\npick(X) :- item_1200(X).\n";
        var args = string.Join(",", Enumerable.Repeat("_", Machine.ArgumentRegisterCount));
        var symbols = engine.Program.Symbols;
        var atoms = symbols.AtomCount;
        var functors = symbols.FunctorCount;
        var rejected = engine.ConsultText(replacement + $"invalid :- too_many({args}).\n", "rules.pl");
        Assert.Contains(rejected.Diagnostics, d => d.Id == CompilerDiagnosticIds.ArityTooLarge);
        Assert.Equal(atoms, symbols.AtomCount);
        Assert.Equal(functors, symbols.FunctorCount);
        Assert.True(engine.Query("pick(old)").Prove());

        engine.ConsultOrThrow(replacement, "rules.pl");
        Assert.True(engine.Query("findall(X, pick(X), [value_1,value_1200])").Prove());

        // The next validator has to copy the expanded set of visible signatures.
        engine.ConsultOrThrow("pick(new).\n", "rules.pl");
        Assert.True(engine.Query("findall(X, pick(X), [new])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultPreservesOverloadedPredicatesAcrossGapsInLiveSymbolIds(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var symbols = engine.Program.Symbols;
        engine.ConsultOrThrow("pick(old).\n", "rules.pl");
        for (var i = 0; i < 4096; i++)
            symbols.InternFunctor($"unused_{i}", 1);

        // Separate the two arities and leave gaps between unary predicates so
        // validation must grow its range buffer before checking the last definition.
        for (var i = 1; i <= 512; i++)
        {
            symbols.InternFunctor($"item_{i}", 1);
            symbols.InternFunctor($"gap_{i}", 1);
        }
        var facts =
            string.Concat(Enumerable.Range(1, 512).Select(i => $"item_{i}(a).\n"))
            + string.Concat(Enumerable.Range(1, 512).Select(i => $"item_{i}(a, b).\n"));
        engine.ConsultOrThrow(facts, "items.pl");
        var atoms = symbols.AtomCount;
        var functors = symbols.FunctorCount;

        var rejected = engine.ConsultText("pick(rejected). :- dynamic(item_512/2).\n", "rules.pl");
        Assert.Equal(CompilerDiagnosticIds.InvalidDynamicDeclaration, Assert.Single(rejected.Diagnostics).Id);
        Assert.Equal(atoms, symbols.AtomCount);
        Assert.Equal(functors, symbols.FunctorCount);
        Assert.True(engine.Query("pick(old), item_512(a, b)").Prove());

        engine.ConsultOrThrow("pick(Y) :- item_512(X), item_512(X, Y).\n", "rules.pl");
        Assert.True(engine.Query("findall(Y, pick(Y), [b])").Prove());
    }

    [Fact]
    public void ReconsultChecksBuiltinsRegisteredOutOfFunctorOrder()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow("pick(old).\n", "rules.pl");
        var symbols = engine.Program.Symbols;
        symbols.InternFunctor("early", 0);
        for (var i = 0; i < 4096; i++)
            symbols.InternFunctor($"unused_{i}", 0);
        engine.ConsultOrThrow(":- dynamic(item/1). item(kept).\n", "items.pl");

        // The last builtin lies beyond the entry table and is registered twice.
        for (var i = 0; i < 512; i++)
            engine.Program.Builtins.Register($"host_{i}", 0, static _ => true);
        engine.Program.Builtins.Register("host_511", 0, static _ => false);
        engine.Program.Builtins.Register("early", 0, static _ => true);

        var atoms = symbols.AtomCount;
        var rejected = engine.ConsultText("pick(rejected). :- dynamic(host_511/0).\n", "rules.pl");
        Assert.Equal(CompilerDiagnosticIds.InvalidDynamicDeclaration, Assert.Single(rejected.Diagnostics).Id);
        Assert.Equal(atoms, symbols.AtomCount);
        Assert.True(engine.Query("pick(old)").Prove());

        engine.ConsultOrThrow("pick(X) :- early, \\+ host_511, item(X).\n", "rules.pl");
        Assert.True(engine.Query("findall(X, pick(X), [kept])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultCanOutgrowTheValidationBufferAndRetryAfterRejection(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var file = Write("rules.pl", "pick(old).\n");
        Assert.True(engine.ConsultFile(file).Success);

        // A short parent expands to a large program. The final rule is rejected
        // only after compiling the included clauses and patching their branches.
        Write("choices.pl", string.Concat(Enumerable.Range(1, 512).Select(i => $"choice({i}).\n")));
        const string replacement = ":- include(choices).\npick(X) :- (choice(512) -> X = last ; X = missing).\n";
        var args = string.Join(",", Enumerable.Repeat("_", Machine.ArgumentRegisterCount));
        Write("rules.pl", replacement + $"invalid :- too_many({args}).\n");
        var length = engine.Program.CodeLength;
        var rejected = engine.ConsultFile(file);
        Assert.Contains(rejected.Diagnostics, d => d.Id == CompilerDiagnosticIds.ArityTooLarge);
        Assert.Equal(length, engine.Program.CodeLength);
        Assert.True(engine.Query("pick(old), \\+ current_predicate(choice/1)").Prove());

        Write("rules.pl", replacement);
        Assert.True(engine.ConsultFile(file).Success);
        Assert.True(engine.Query("findall(X,pick(X),[last]), choice(1), \\+ choice(513)").Prove());

        Write("choices.pl", "choice(1).\n");
        Assert.True(engine.ConsultFile(file).Success);
        Assert.True(engine.Query("findall(X,pick(X),[missing]), \\+ choice(512)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultReadsWithTheCurrentConversionsAndPublishesDirectivesOnce(PrologLanguageMode mode)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };
        const string file = "reader.pl";
        const string replacement = """
            :- op(500, xfx, joins).
            :- set_prolog_flag(double_quotes, atom).
            value(k joins "hi").
            :- initialization(write(ready)).

            """;
        engine.ConsultOrThrow("value(old).\n", file);
        Assert.True(engine.Query("char_conversion(k,x), set_prolog_flag(char_conversion,on)").Prove());
        engine.ConsultOrThrow(replacement, file);
        Assert.Equal("", output.ToString());
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("ready", output.ToString());
        Assert.True(engine.Query("value(x joins hi), current_prolog_flag(double_quotes, chars)").Prove());

        Assert.True(engine.Query("set_prolog_flag(char_conversion,off)").Prove());
        engine.ConsultOrThrow(replacement, file);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("readyready", output.ToString());
        Assert.True(engine.Query("findall(X,value(X),[k joins hi])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void CharacterConversionCanIntroduceQuotedTextOnFirstLoadAndReplacement(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        Assert.True(engine.Query("char_conversion('#', '\"'), set_prolog_flag(char_conversion, on)").Prove());
        const string file = "converted.pl";
        // Conversion supplies the opening quote. Inside quoted text the lexer reads the closing quote literally.
        const string source = "plain(x). item(f(#ab\")). plain(y).\n";
        engine.ConsultOrThrow(source, file);
        Assert.True(engine.Query("item(f([a,b])), findall(X,plain(X),[x,y])").Prove());

        Assert.True(engine.Query("set_prolog_flag(double_quotes, codes)").Prove());
        engine.ConsultOrThrow(source, file);
        Assert.True(engine.Query("item(f([97,98])), findall(X,plain(X),[x,y])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultKeepsQuotedHeadsAndBodiesScopedToOneReplacement(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        const string file = "quotes.pl";
        const string replacement = """
            item("a", X) :- X = "b".
            :- set_prolog_flag(double_quotes, atom).
            item("a", X) :- X = "b".
            :- set_prolog_flag(double_quotes, codes).
            item("a", X) :- X = "b".

            """;

        engine.ConsultOrThrow("item(old, value).\n", file);
        Assert.False(engine.ConsultText(replacement + "bad --> 42.\n", file).Success);
        Assert.True(engine.Query("item(old, value), current_prolog_flag(double_quotes, chars)").Prove());

        engine.ConsultOrThrow(replacement, file);
        Assert.True(engine.Query("findall(K-V,item(K,V),[[a]-[b],a-b,[97]-[98]])").Prove());

        Assert.True(engine.Query("set_prolog_flag(double_quotes, codes)").Prove());
        engine.ConsultOrThrow(replacement, file);
        Assert.True(engine.Query("findall(K-V,item(K,V),[[97]-[98],a-b,[97]-[98]])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultReadsQuotedTextAcrossIncludeBoundaries(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var parent = Write("parent.pl", "item(old).\n");
        Assert.True(engine.ConsultFile(parent).Success);

        Write("parent.pl", ":- set_prolog_flag(double_quotes, atom).\n:- include(part).\nitem(\"b\").\n");
        Write("part.pl", "item(\"a\").\n:- set_prolog_flag(double_quotes, codes).\n");
        Assert.True(engine.ConsultFile(parent).Success);
        Assert.True(engine.Query("findall(X,item(X),[a,[98]])").Prove());

        Write("part.pl", "item(\"c\").\n");
        Assert.True(engine.ConsultFile(parent).Success);
        Assert.True(engine.Query("findall(X,item(X),[c,b]), current_prolog_flag(double_quotes, chars)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void SuccessfulReconsultEndsOldReaderEnumerations(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow("mapping(I) :- current_char_conversion(I,_). name_of_op(N) :- current_op(_,_,N).\n", "names.pl");
        engine.ConsultOrThrow("value(old).\n", "reader.pl");
        Assert.True(engine.Query("set_prolog_flag(char_conversion,off), char_conversion(a,x), char_conversion(b,y)").Prove());
        using var reader = new Machine(engine.Program);
        var host = new PrologHost(reader);
        foreach (var name in new[] { "mapping", "name_of_op" })
        {
            using var answers = host.CallAll(host.Bind(name, 1), PrologInput.Output).GetEnumerator();
            Assert.True(answers.MoveNext());
            engine.ConsultOrThrow("value(new).\n", "reader.pl");
            Assert.False(answers.MoveNext());
        }
        Assert.True(engine.Query("findall(I,current_char_conversion(I,_),[a,b]), value(new)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultPublishesModuleReaderChangesForLaterBodies(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(":- module(words). :- end_module(words).\n", "interface.pl");
        engine.ConsultOrThrow(":- body(words). first(old). :- end_body(words).\n", "body.pl");
        engine.ConsultOrThrow(":- body(words). :- op(500,xfx,joins). first(a joins b). :- end_body(words).\n", "body.pl");
        engine.ConsultOrThrow(":- body(words). later(c joins d). :- end_body(words).\n", "later.pl");
        Assert.True(engine.Query(@"words:first(joins(a,b)), words:later(joins(c,d)), \+ current_op(_,_,joins)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ReconsultDoesNotPublishDependenciesOfRejectedText(PrologLanguageMode mode)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };
        var file = Write("parent.pl", "rule(old) --> [t].\n");
        Assert.True(engine.ConsultFile(file).Success);
        Write("dep.pl", "dependency(ok). :- initialization(write(loaded)).\n");
        var included = Write("included.pl", "rule(new) --> [t].\n");
        const string replacement = ":- ensure_loaded(dep). :- include(included).\n";
        Write("parent.pl", replacement + "bad --> 42.\n");
        var rejected = engine.ConsultFile(file);
        Assert.Equal(CompilerDiagnosticIds.InvalidGrammarRule, Assert.Single(rejected.Diagnostics).Id);
        Assert.False(engine.WasIncluded(included));
        Assert.False(engine.Query("current_predicate(dependency/1)").Prove());
        Assert.True(engine.Query("phrase(rule(old),[t])").Prove());
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("", output.ToString());

        Write("parent.pl", replacement);
        Assert.True(engine.ConsultFile(file).Success);
        Assert.True(engine.WasIncluded(included));
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("loaded", output.ToString());
        Assert.True(engine.Query("dependency(ok), findall(X,phrase(rule(X),[t]),[new])").Prove());
    }

    [Fact]
    public void ReconsultDoesNotInstallImportsUntilTheReplacementIsValid()
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine { Output = output };
        var path = Write("client.pl", "value(old).\n");
        Assert.True(engine.ConsultFile(path).Success);
        Write("provider.pl", ":- module(provider,[token//1]). token(ok) --> [t]. :- initialization(write(dep)).\n");
        const string replacement = """
            :- use_module(provider).
            value(new).
            :- initialization((phrase(token(X),[t]),write(X))).

            """;
        Write("client.pl", replacement + "bad --> 42.\n");
        var rejected = engine.ConsultFile(path);
        Assert.Equal(CompilerDiagnosticIds.InvalidGrammarRule, Assert.Single(rejected.Diagnostics).Id);
        Assert.False(engine.Query("current_module(provider)").Prove());
        Assert.False(engine.Query("current_predicate(token/3)").Prove());
        Assert.True(engine.Query("findall(X,value(X),[old])").Prove());
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("", output.ToString());

        Write("client.pl", replacement);
        Assert.True(engine.ConsultFile(path).Success);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("depok", output.ToString());
        Assert.True(engine.ConsultFile(path).Success);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("depokok", output.ToString());
        Assert.True(engine.Query("findall(X,value(X),[new])").Prove());
    }

    [Fact]
    public void ReconsultProtectsADeclarationOnlySource()
    {
        using var engine = new PrologEngine();
        const string declaration = ":- dynamic(item//1). ";
        engine.ConsultOrThrow(declaration, "declared.pl");
        Assert.True(engine.Query("assertz((item(runtime) --> [t]))").Prove());
        var rejected = engine.ConsultText(declaration + "item(leak) --> [t]. bad --> 42.", "declared.pl");
        Assert.Equal(CompilerDiagnosticIds.InvalidGrammarRule, Assert.Single(rejected.Diagnostics).Id);
        Assert.True(engine.Query("findall(X,phrase(item(X),[t]),[runtime])").Prove());
    }

    [Fact]
    public void ReconsultFromRunningGoalCatchesErrorAndRetriesSameFile()
    {
        using var engine = new PrologEngine();
        const string declaration = ":- dynamic(word//1). ";
        var path = Write("words.pl", declaration + "word(a) --> [t]. word(b) --> [t].\n");
        var consult = $"consult({Quote(path)})";
        Assert.True(engine.Query(consult).Prove());
        Write("words.pl", declaration + "word(leaked) --> [t]. bad --> 42.\n");
        Assert.True(engine.Query($"catch(({consult},fail),error(syntax_error(_),_),true)").Prove());
        Assert.True(engine.Query("findall(X,phrase(word(X),[t]),[a,b])").Prove());

        Write("words.pl", declaration + "word(new) --> [t].\n");
        Assert.True(engine.Query(consult).Prove());
        Assert.True(engine.Query("findall(X,phrase(word(X),[t]),[new])").Prove());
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetargetingALinkDuringConsultKeepsTheOriginalLoadAndAllowsTheNewTarget(bool dependency)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links may require privileges on Windows.");
        using var engine = new PrologEngine();
        var first = Write("first.pl", dependency ? "original(old).\n" : "original(old). :- redirect_link.\n");
        var second = Write("second.pl", "replacement(ok).\n");
        var link = Path.Combine(_directory, "alias.pl");
        File.CreateSymbolicLink(link, first);
        engine.Program.Builtins.Register(
            "redirect_link",
            0,
            _ =>
            {
                File.Delete(link);
                File.CreateSymbolicLink(link, second);
                return true;
            }
        );

        if (dependency)
        {
            // Validation reads the first target. The directive runs before publication
            // reaches ensure_loaded/1, which must keep that text and its identity together.
            var parent = Write("parent.pl", "parent(old).\n");
            Assert.True(engine.ConsultFile(parent).Success);
            Write("parent.pl", "parent(new). :- redirect_link. :- ensure_loaded(alias).\n");
            Assert.True(engine.ConsultFile(parent).Success);
        }
        else
        {
            Assert.True(engine.ConsultFile(link).Success);
        }

        Assert.True(engine.Query("original(old), \\+ current_predicate(replacement/1)").Prove());
        Assert.True(engine.Query($"ensure_loaded({Quote(link)}), current_predicate(replacement/1), replacement(ok)").Prove());
        Write("first.pl", "original(new).\n");
        Assert.True(engine.ConsultFile(first).Success);
        Assert.True(engine.Query("findall(X, original(X), [new])").Prove());
    }

    [Fact]
    public void ConsultingThroughALinkResolvesIncludesBesideTheLinkAndReplacesByTarget()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links may require privileges on Windows.");
        using var engine = new PrologEngine();
        Directory.CreateDirectory(Path.Combine(_directory, "real"));
        var target = Write("real/main.pl", ":- dynamic item/1. :- include(part).\n");
        var link = Path.Combine(_directory, "alias.pl");
        File.CreateSymbolicLink(link, target);
        var part = Write("part.pl", "item(alias).\n");
        Write("real/part.pl", "item(target).\n");

        Assert.True(engine.ConsultFile(link).Success);
        Assert.Equal([link, part], engine.SourcesRead);
        Assert.True(engine.Query("findall(X, item(X), [alias])").Prove());
        Assert.True(engine.ConsultFile(target).Success);
        Assert.True(engine.Query("findall(X, item(X), [target])").Prove());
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
