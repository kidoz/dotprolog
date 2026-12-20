using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// Modules: what a file exports, what it keeps to itself, and how a call inside one is resolved.
/// </summary>
public sealed class ModuleTests : IDisposable
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrdinaryCaretUsesTheLocalOrImportedPredicateAndKeepsItsData(bool import)
    {
        Write("replacement.pl", ":- module(replacement, [(^)/2]). '^'(tag, payload).\n");
        var definition = import ? ":- use_module('replacement.pl', [(^)/2])." : "'^'(tag, payload).";
        var path = Write(
            "client.pl",
            $"""
            :- module(client, [go/0]).
            {definition}
            payload :- fail.
            row(a,1).
            row(b,2).
            go :- tag^payload, client:(tag^payload),
                  G = tag^payload, call(G),
                  findall(ok, tag^payload, [ok]),
                  aggregate_all(count, tag^payload, 1),
                  bagof(ok, (true, tag^payload), [ok]),
                  bagof(X, K^row(K,X), [1,2]),
                  setof(Y, client:(J^row(J,Y)), [1,2]),
                  aggregate(count, A^B^row(A,B), 2),
                  aggregate(count, C, D^row(D,C), 2),
                  8 is 2^3, write(ok).
            :- initialization(go).
            """ + "\n"
        );

        Assert.Equal("ok", RunFile(path));
    }

    [Fact]
    public void EarlierUserMetaReplacementsRemainVisibleInACompatibilityModule()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow("phrase(payload, two). clause(payload, data).\n", "user.pl");
        engine.ConsultOrThrow(
            """
            :- module(client, [go/0]).
            payload :- fail.
            go :- phrase(payload, two), client:phrase(payload, two),
                  clause(payload, data), G = clause(payload, data), call(G).
            """ + "\n",
            "client.pl"
        );

        Assert.True(engine.Query("client:go").Prove());
    }

    [Fact]
    public void ImportedMetaReplacementsUseTheDefiningModuleAndDeclaredGoalPosition()
    {
        Write(
            "other.pl",
            """
            :- module(other, [phrase/2, phrase/3, clause/2]).
            :- meta_predicate(phrase(*, 0)).
            phrase(payload, Goal) :- call(Goal).
            phrase(payload, X, X).
            clause(payload, data).
            """ + "\n"
        );
        var path = Write(
            "client.pl",
            """
            :- module(client, [go/0]).
            :- use_module('other.pl', [phrase/2, phrase/3, clause/2]).
            local.
            payload :- fail.
            rule --> phrase(payload).
            go :- phrase(payload, local), client:phrase(payload, local),
                  G = phrase(payload, local), call(G),
                  rule([a], [a]), client:phrase(payload, [b], [b]),
                  H = clause(payload, data), call(H), write(ok).
            :- initialization(go).
            """ + "\n"
        );

        Assert.Equal("ok", RunFile(path));
    }

    [Fact]
    public void ImportedCaretUsesItsOwnMetaDeclarationOnlyInTheImportingModule()
    {
        Write(
            "runner.pl",
            """
            :- module(runner, [(^)/2]).
            :- meta_predicate('^'(0, *)).
            '^'(G, payload) :- call(G).
            """ + "\n"
        );
        Write(
            "client.pl",
            """
            :- module(client, [go/0]).
            :- use_module('runner.pl', [(^)/2]).
            payload :- fail.
            local.
            go :- local^payload, G = local^payload, call(G).
            """ + "\n"
        );
        var path = Write(
            "main.pl",
            """
            :- use_module('client.pl', [go/0]).
            :- initialization((go, fail^true, write(ok))).
            """ + "\n"
        );

        Assert.Equal("ok", RunFile(path));
    }

    [Fact]
    public void ReplacementCollectorKeepsItsCaretArgumentAsData()
    {
        var path = Write(
            "client.pl",
            """
            :- module(client, [go/0]).
            bagof(ok, tag^payload, [ok]).
            '^'(_, _) :- fail.
            payload :- fail.
            go :- bagof(ok, tag^payload, [ok]), client:bagof(ok, tag^payload, [ok]), write(ok).
            :- initialization(go).
            """ + "\n"
        );

        Assert.Equal("ok", RunFile(path));
    }

    [Fact]
    public void PredefinedCaretCallsItsRightOperandInTheCallingModule()
    {
        var path = Write(
            "client.pl",
            """
            :- module(client, [go/0]).
            row(a).
            row(b).
            go :- findall(X, tag^row(X), [a,b]), G = tag^row(b), call(G), write(ok).
            :- initialization(go).
            """ + "\n"
        );

        Assert.Equal("ok", RunFile(path));
    }

    [Fact]
    public void ModernMetaReplacementsReceiveDataThroughQualifiedAndRuntimeCalls()
    {
        const PrologLanguageMode mode = PrologLanguageMode.Modern;
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "modern_meta_replacements.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "modern_meta_replacements.pl");
        Assert.True(engine.Query("modern_meta_replacements:verify").Prove());
    }

    [Fact]
    public void StrictIsoResolvesImportedCaretAndPreservesExistentialGoals()
    {
        const PrologLanguageMode mode = PrologLanguageMode.StrictIso;
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_caret.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "caret.pl");
        Assert.True(engine.Query("caller:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void ForwardReexportsPreserveMetaCallsAndProvenance(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_reexports.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "reexports.pl");
        Assert.True(engine.Query("reexport_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoDatabaseUpdatesRequireTheDefiningModule(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_updates.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "updates.pl");
        Assert.True(engine.Query("verify_updates").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoDatabaseUpdatesRespectPredefinedNamesInTheSelectedMode(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(store). :- end_module(store).
            :- body(store). :- end_body(store).
            local_only(original).
            """ + "\n",
            "store.pl"
        );
        var modules = new ModuleTable(engine.Program.Modules);
        void Reject(string operation, string name, int arity)
        {
            var goal = $"catch(({operation}, fail), error(permission_error(modify, static_procedure, {name}/{arity}), _), true)";
            Assert.True(engine.Query(goal).Prove(), operation);
            Assert.False(modules.Defines("store", new PredicateIndicator(name, arity)), operation);
        }

        Reject("assertz(store:atom_length(a, 2))", "atom_length", 2);
        Reject("store:asserta(var(_))", "var", 1);
        Reject("retractall(store:call(_, _))", "call", 2);
        Reject("G = retract(store:throw(_)), call(G)", "throw", 1);
        Reject("abolish(store:once/1)", "once", 1);

        if (mode == PrologLanguageMode.Modern)
        {
            Reject("assert(store:integer(_))", "integer", 1);
            Reject("assertz(store:length(a, b))", "length", 2);
        }
        else
        {
            Assert.True(engine.Query("assertz(store:length(a, b)), store:length(a, b), abolish(store:length/2)").Prove());
        }

        Assert.True(engine.Query("assertz(store:local_only(copy)), store:local_only(copy), local_only(original)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleClausesFollowBodyOrder(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_clauses.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "clauses.pl");
        Assert.True(engine.Query("series_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleClausesExtendInstalledMultifileProcedures(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_clauses.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "clauses.pl");
        engine.ConsultOrThrow(
            """
            :- body(series).
            :- multifile([step_value/1, first_only/1]).
            step_value(later).
            first_only(later).
            :- end_body(series).
            """ + "\n",
            "later.pl"
        );
        Assert.True(engine.Query("findall(V, series_client:step_value(V), [old,rule,middle,later])").Prove());
        Assert.True(engine.Query("findall(V, series:first_only(V), [head])").Prove());
        Assert.True(engine.Query("findall(V, clause(series:step_value(V),true), [old,middle,later])").Prove());
        engine.ConsultOrThrow(":- body(series). :- multifile(step_value/1). step_value(end). :- end_body(series).\n", "end.pl");
        Assert.True(engine.Query("findall(V, series:step_value(V), [old,rule,middle,later,end])").Prove());
        Assert.True(
            engine.Query("catch((step_value(_), fail), error(existence_error(procedure,step_value/1), _), true)").Prove()
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleClausesRejectPredefinedDeclarationsWithoutShadowingThem(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(":- module(guarded). :- end_module(guarded).\n", "interface.pl");
        foreach (
            var (source, culprit) in new[]
            {
                ("invalid:fact.", "invalid:fact"),
                ("true.", "true"),
                ("call(_).", "call(_)"),
                (":- multifile(write/1).", "write/1"),
                (":- discontiguous('!'/0).", "'!'/0"),
                (":- dynamic(call/1).", "call/1"),
                (":- dynamic(catch/3).", "catch/3"),
            }
        )
        {
            var text = $":- body(guarded). {source} :- end_body(guarded).\n";
            var result = engine.ConsultText(text, "bad.pl");
            var error = Assert.Single(result.Diagnostics);
            Assert.Equal(CompilerDiagnosticIds.InvalidIsoModuleText, error.Id);
            Assert.Equal(text.IndexOf(culprit, StringComparison.Ordinal), error.Span.Start);
            Assert.True(engine.Program.Modules.TryGet("guarded", out var module));
            Assert.Empty(module!.Predicates);
        }
        Assert.True(engine.Query("guarded:call(true), guarded:predicate_property(write(_), built_in)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleClausesKeepDiscontiguousProceduresLocal(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(one). :- end_module(one).
            :- module(two). :- end_module(two).
            :- body(one). :- discontiguous(token//1). token(first) --> [a]. :- end_body(one).
            :- body(two). token(other) --> [a]. :- end_body(two).
            :- body(one). token(second) --> [a]. :- end_body(one).
            """ + "\n",
            "grammar.pl"
        );
        Assert.True(engine.Query("findall(T, one:token(T, [a], []), [first,second])").Prove());
        Assert.True(engine.Query("findall(T, two:token(T, [a], []), [other])").Prove());
        Assert.True(engine.Query("findall(T, clause(one:token(T,_,_), _), [first,second])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleContextFollowsTheCallingModule(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_context.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "context.pl");
        var output = new StringWriter();
        engine.Output = output;
        engine.Input = new StringReader("x joins \"ok\". x. 1_2. 1r2.\n");
        Assert.True(engine.Query("context_client:verify").Prove());
        Assert.Equal(
            "y joins ok\ny joins ok\ny joins ok\ny joins ok\njoins(y,ok)\ny joins ok\njoins(y,ok)\n",
            output.ToString().ReplaceLineEndings("\n")
        );
        Assert.True(
            engine
                .Query(
                    mode == PrologLanguageMode.StrictIso
                        ? "catch((context_source:read_term(_, []), fail), error(syntax_error(_), _), true), "
                            + "catch((context_source:read_term(_, []), fail), error(syntax_error(_), _), true)"
                        : "context_source:read_term(12, []), context_source:read_term(1r2, [])"
                )
                .Prove()
        );
    }

    [Fact]
    public void IsoModuleContextUsesTheUserOccursCheckDuringUnification()
    {
        using var engine = new PrologEngine(PrologLanguageMode.Modern);
        engine.ConsultOrThrow(":- module(user). :- end_module(user).\n", "user.pl");
        Assert.True(
            engine.Query("set_prolog_flag(occurs_check,true), user:current_prolog_flag(occurs_check,true), \\+ X = f(X)").Prove()
        );
        Assert.True(engine.Query("user:set_prolog_flag(occurs_check,false), X = f(X)").Prove());
    }

    [Fact]
    public void IsoModuleContextKeepsUserStateDuringNamedPreparation()
    {
        using var engine = new PrologEngine(PrologLanguageMode.Modern);
        var output = new StringWriter();
        engine.Output = output;
        engine.ConsultOrThrow(
            """
            :- module(named).
            :- op(500,xfx,joins).
            :- set_prolog_flag(double_quotes,atom).
            :- end_module(named).
            :- body(named).
            :- user:writeq(joins(a,b)).
            :- (user:current_prolog_flag(double_quotes,Q), write(Q)).
            :- user:op(600,xfx,pairs).
            :- end_body(named).

            """,
            "directives.pl"
        );
        Assert.Equal("joins(a,b)chars", output.ToString());
        Assert.True(engine.Query("current_op(600,xfx,pairs), \\+ named:current_op(_,_,pairs)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern, false)]
    [InlineData(PrologLanguageMode.StrictIso, false)]
    [InlineData(PrologLanguageMode.Modern, true)]
    [InlineData(PrologLanguageMode.StrictIso, true)]
    public void IsoModuleContextSharesUserStateAcrossQualification(PrologLanguageMode mode, bool explicitInterface)
    {
        using var engine = new PrologEngine(mode);
        if (explicitInterface)
        {
            engine.ConsultOrThrow(
                ":- module(user). :- op(500,xfx,joins). :- set_prolog_flag(double_quotes,atom). :- end_module(user).\n",
                "user.pl"
            );
        }
        else
        {
            Assert.True(engine.Query("user:op(500,xfx,joins), user:set_prolog_flag(double_quotes,atom)").Prove());
        }

        Assert.True(engine.Query("current_op(500,xfx,joins), current_prolog_flag(double_quotes,atom)").Prove());
        Assert.True(engine.Query("a joins \"ok\" == joins(a,ok)").Prove());
        Assert.True(
            engine.Query("char_conversion(x,y), set_prolog_flag(char_conversion,on), user:current_char_conversion(x,y)").Prove()
        );
        var output = new StringWriter();
        engine.Output = output;
        engine.Input = new StringReader("x joins \"ok\". x joins \"ok\".\n");
        Assert.True(
            engine.Query("read_term(T,[]), T == joins(y,ok), user:read_term(T,[]), writeq(T), nl, user:writeq(T)").Prove()
        );
        Assert.Equal("y joins ok\ny joins ok", output.ToString().ReplaceLineEndings("\n"));
        Assert.True(
            engine
                .Query(
                    "op(0,'xfx',joins), \\+ user:current_op(_,_,joins), user:char_conversion('x','x'), \\+ current_char_conversion('x',y)"
                )
                .Prove()
        );
        Assert.True(engine.Query("set_prolog_flag(double_quotes,codes), user:current_prolog_flag(double_quotes,codes)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleRetrievalDistinguishesUserAtomsFromModuleKeys(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_retrieval.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "retrieval.pl");
        Assert.True(engine.Query("retrieval_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleRetrievalAgreesWithCallsAndHostBindings(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(store).
            :- end_module(store).
            :- body(store).
            p(stored).
            :- end_body(store).
            '\x1f\Mstore\x1f\p'(local).
            """ + "\n",
            "store.pl"
        );
        const string name = @"'\x1f\Mstore\x1f\p'";
        Assert.True(engine.Query($"findall(A,current_predicate({name}/A),[1])").Prove());
        Assert.True(engine.Query($"predicate_property({name}(_),defined_in(user))").Prove());
        Assert.True(engine.Query($"{name}(local)").Prove());
        Assert.True(engine.Query($"G = {name}(X), findall(X,call(G),[local])").Prove());
        Assert.True(engine.Query($"findall(X,({name}(X),true),[local])").Prove());
        Assert.True(engine.Query("findall(X,store:p(X),[stored])").Prove());
        var host = new PrologHost(engine.Machine);
        var predicate = host.Bind("\u001fMstore\u001fp", 1);
        Assert.True(host.Prove(predicate, PrologInput.Atom("local")));
        Assert.False(host.Prove(predicate, PrologInput.Atom("stored")));
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleVisibilityIsStableAcrossDatabaseChanges(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_visibility.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "visibility.pl");
        Assert.True(engine.Query("catch((item(_), fail), error(existence_error(procedure,item/1), _), true)").Prove());
        var host = new PrologHost(engine.Machine);
        Assert.True(host.Prove(host.Bind("item", 1), PrologInput.Atom("a")));
        Assert.True(engine.Query("visibility_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleUpdateErrorsPreserveTheDatabase(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_errors.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "errors.pl");
        Assert.True(engine.Query("error_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleConversionPreservesDelayedGoalsAndCuts(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_conversion.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "conversion.pl");
        Assert.True(engine.Query("route_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleControlsPreserveContextAcrossExceptions(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_controls.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "controls.pl");
        Assert.True(engine.Query("control_client:verify").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleMetaArgumentsKeepTheirCallingContext(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_meta.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "meta.pl");
        Assert.True(engine.Query("meta_client:verify").Prove());
        engine.ConsultOrThrow(":- body(user). :- import(meta_bridge). :- end_body(user).\n", "import.pl");
        engine.ConsultOrThrow("later(G, R) :- meta_seen(G, R). fixed(R) :- meta_seen(task, R).\n", "later.pl");
        Assert.True(engine.Query("later(task, A), A == user:task, fixed(B), B == user:task").Prove());
        Assert.True(engine.Query("later(meta_owner:task, A), A == meta_owner:task").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleMetaPredicatesInUserQualifyDirectAndRuntimeQueries(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(user).
            :- metapredicate(inspect(:,*)).
            :- end_module(user).
            :- body(user).
            inspect(G, G).
            :- end_body(user).
            """ + "\n",
            "inspect.pl"
        );
        Assert.True(engine.Query("inspect(task, A), A == user:task").Prove());
        Assert.True(engine.Query("G = inspect(task, B), call(G), B == user:task").Prove());
        Assert.True(engine.Query("inspect(other:task, C), C == other:task").Prove());
        Assert.True(engine.Query("inspect(V, D), var(V), D == user:V").Prove());
    }

    [Theory]
    [InlineData("[first(:), bad(42), last(*)]", "42")]
    [InlineData("(first(:), bad(M), last(*))", "M")]
    [InlineData("[first(:), bad/1, last(*)]", "bad")]
    [InlineData("[first(:), bad, last(*)]", "bad")]
    [InlineData("[first(:), once(:), last(*)]", "once(:)")]
    public void IsoModuleMetaRejectsTheWholeInvalidDeclaration(string selection, string culprit)
    {
        const string prefix = ":- module(checks). :- metapredicate(kept(:)). :- metapredicate(";
        var source = prefix + selection + "). :- end_module(checks).\n";
        foreach (var mode in new[] { PrologLanguageMode.Modern, PrologLanguageMode.StrictIso })
        {
            using var engine = new PrologEngine(mode);
            var result = engine.ConsultText(source, "bad-modes.pl");
            var diagnostic = Assert.Single(result.Diagnostics);
            Assert.Equal(CompilerDiagnosticIds.InvalidIsoModuleText, diagnostic.Id);
            Assert.Equal(source.IndexOf(culprit, prefix.Length, StringComparison.Ordinal), diagnostic.Span.Start);
            var modules = new ModuleTable(engine.Program.Modules);
            Assert.True(modules.Exports("checks", new("kept", 1)));
            foreach (var name in new[] { "first", "bad", "last" })
            {
                Assert.False(modules.Exports("checks", new(name, 1)));
                Assert.Null(modules.DeclaredMetaArgumentsOf("checks", new(name, 1)));
            }
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleMetaDeclarationsRequireLocalDefinitions(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var loaded = engine.ConsultText(
            """
            :- module(provider). :- export(run/1). :- end_module(provider).
            :- module(client). :- metapredicate([run(:), missing(:)]). :- end_module(client).
            :- body(provider). run(G) :- call(G). :- end_body(provider).
            :- body(client). :- import(provider). :- end_body(client).
            """ + "\n",
            "missing.pl"
        );
        Assert.Contains(
            loaded.Diagnostics,
            d => d.Id == CompilerDiagnosticIds.InvalidIsoModuleText && d.Message.Contains("run/1", StringComparison.Ordinal)
        );
        Assert.Contains(
            loaded.Diagnostics,
            d => d.Id == CompilerDiagnosticIds.InvalidIsoModuleText && d.Message.Contains("missing/1", StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleExecutionUsesVisibleProceduresAndModuleFlags(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_execution.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "execution.pl");
        Assert.True(engine.Query("findall(X, exec_user(X), [first,second])").Prove());
        Assert.True(engine.Query("findall(X, user:exec_pick(X), [first,second])").Prove());
        Assert.True(engine.Query("findall(X, exec_pick(X), [first,second])").Prove());
        Assert.True(engine.Query("findall(X, (G = exec_pick(X), call(G)), [first,second])").Prove());
        Assert.True(engine.Query("exec_pick(first)").Prove());
        var host = new PrologHost(engine.Machine);
        var pick = host.Bind("exec_pick", 1);
        Assert.True(host.Prove(pick, PrologInput.Atom("second")));
        Assert.False(host.Prove(pick, PrologInput.Atom("wrong")));
        Assert.True(engine.Query("exec_client:verify").Prove());
        engine.ConsultOrThrow(
            """
            :- module(future). :- export(future_pick/1). :- end_module(future).
            :- body(future). future_pick(a). future_pick(b). :- end_body(future).
            :- body(exec_late). :- import(future, future_pick/1). :- end_body(exec_late).
            """ + "\n",
            "future.pl"
        );
        Assert.True(engine.Query("findall(X, exec_late:read_later(X), [a,b])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleExecutionReportsWarningsInTheLookupModule(PrologLanguageMode mode)
    {
        var warnings = new StringWriter();
        using var engine = new PrologEngine(mode) { Error = warnings };
        engine.ConsultOrThrow(
            """
            :- module(warn).
            :- set_prolog_flag(unknown, warning).
            :- end_module(warn).
            :- body(warn).
            test :- missing(1).
            :- end_body(warn).
            """ + "\n",
            "warning.pl"
        );
        Assert.False(engine.Query("warn:test").Prove());
        Assert.False(engine.Query("call(warn:absent)").Prove());
        Assert.True(engine.Query("warn:set_prolog_flag(unknown, fail), \\+ warn:test").Prove());
        Assert.True(engine.Query("catch((missing(_), fail), error(existence_error(procedure, missing/1), _), true)").Prove());
        Assert.Equal(
            "Warning: undefined procedure warn:missing/1\nWarning: undefined procedure warn:absent/0\n",
            warnings.ToString().ReplaceLineEndings("\n")
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleExecutionRetainsExplicitUserUnknownAcrossBodies(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(user).
            :- set_prolog_flag(unknown, fail).
            :- end_module(user).
            initial :- current_prolog_flag(unknown, fail).
            """ + "\n",
            "explicit-user.pl"
        );
        engine.ConsultOrThrow(":- body(user). later :- missing. :- end_body(user).\n", "later.pl");
        Assert.True(engine.Query("initial, user:current_prolog_flag(unknown, fail)").Prove());
        Assert.False(engine.Query("later").Prove());
        var host = new PrologHost(engine.Machine);
        Assert.False(host.Prove(host.Bind("missing", 0)));
        Assert.True(engine.Query("set_prolog_flag(unknown,error)").Prove());
        Assert.Throws<PrologException>(() => host.Bind("missing", 0));
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleExecutionSharesUnknownAcrossUserCalls(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(isolated). :- end_module(isolated).
            :- initialization((set_prolog_flag(unknown,fail), \+ missing)).
            """ + "\n",
            "user.pl"
        );
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.True(engine.Query("current_prolog_flag(unknown,fail), \\+ user:missing").Prove());
        Assert.True(
            engine
                .Query("catch((isolated:missing, fail), error(existence_error(procedure, isolated:missing/0), _), true)")
                .Prove()
        );
        Assert.True(engine.Query("set_prolog_flag(unknown,error), user:current_prolog_flag(unknown,error)").Prove());
        Assert.True(engine.Query("user:set_prolog_flag(unknown,fail), \\+ missing").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleControlsKeepNestedCutsInTheEnclosingMetaCall(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        Assert.True(engine.Query("findall(X, call(((X = a ; X = b), user:(!, true))), [a])").Prove());
        Assert.True(engine.Query("findall(X, call(((X = a ; X = b), user:call(!))), [a,b])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleControlsRejectCyclicGoalsButAllowSharing(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        foreach (var goal in new[] { "G = user:G", "G = (true, G)", "G = (true, user:G)" })
        {
            Assert.True(
                engine.Query($"{goal}, catch((call(user:G), fail), error(representation_error(cyclic_term), _), true)").Prove(),
                goal
            );
        }

        Assert.True(engine.Query("G = (true, true), call(user:(G, G))").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleControlsValidateNestedGoalsBeforeAnyEffects(PrologLanguageMode mode)
    {
        var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };
        engine.ConsultOrThrow(":- module(m). :- end_module(m).\n", "controls.pl");
        foreach (var goal in new[] { "(write(side), m:4)", "m:(write(side), user:(fail, 4))", "m:(true ; user:4)" })
        {
            Assert.True(
                engine.Query($"G = {goal}, catch((call(G), fail), error(type_error(callable, C), _), C == G)").Prove(),
                goal
            );
        }

        Assert.True(
            engine
                .Query("m:catch((write(side), user:4), error(type_error(callable, C), _), C == m:(write(side), user:4))")
                .Prove()
        );
        Assert.Equal("", output.ToString());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleConversionDistinguishesExplicitUserFromPlainVariableGoals(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        Assert.True(engine.Query("assertz((plain(G) :- G)), clause(plain(X), B), B == call(X)").Prove());
        Assert.True(engine.Query("assertz(user:(whole(G) :- G)), clause(whole(X), B), B == call(user:X)").Prove());
        Assert.True(engine.Query("user:assertz((scoped(G) :- G)), clause(scoped(X), B), B == call(user:X)").Prove());
        Assert.True(engine.Query("assertz((user:head(G) :- G)), retract((head(X) :- B)), B == call(user:X)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleUpdateErrorsDistinguishPlainPatternsFromQualifiedRules(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(":- dynamic(p/1). p(a).\n", "plain.pl");
        Assert.False(engine.Query("retract((p(_) :- 3))").Prove());
        foreach (var goal in new[] { "retract((user:p(_) :- 3))", "retract(user:(p(_) :- 3))", "user:retract((p(_) :- 3))" })
        {
            Assert.True(engine.Query($"catch(({goal}, fail), error(type_error(callable, 3), _), true)").Prove(), goal);
        }

        Assert.True(engine.Query("retract((user:p(a) :- B)), B == true").Prove());
        Assert.True(engine.Query("assertz((user:q(X) :- user:payload(X, 4:3))), clause(q(Y), payload(Y, 4:3))").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleVisibilityFromHostQueriesIncludesImportsOnce(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(store). :- export(p/1). :- end_module(store).
            :- body(store). p(a). hidden. :- end_body(store).
            :- body(user). :- import(store). local_only. :- end_body(user).
            """ + "\n",
            "store.pl"
        );
        Assert.True(engine.Query("findall(N, current_predicate(p/N), [1])").Prove());
        Assert.False(engine.Query("current_predicate(hidden/0)").Prove());
        Assert.False(engine.Query("clause(store:local_only, _)").Prove());
        Assert.True(engine.Query("current_predicate(store:hidden/0)").Prove());
        Assert.True(engine.Query("findall(I, current_predicate(user:store:I), [p/1,hidden/0])").Prove());
        Assert.True(
            engine.Query("catch(current_predicate(store:missing:_), error(existence_error(module,missing),_), true)").Prove()
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleClausesReplaceTheSameFileAndKeepOtherContributions(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(":- module(store). :- end_module(store).\n", "interface.pl");
        const string first = """
            :- body(store).
            :- multifile(item/1).
            :- discontiguous(local/1).
            item(a). local(a).
            :- end_body(store).
            :- body(store).
            item(b). local(b).
            :- end_body(store).
            """;
        const string other = ":- body(store). :- multifile(item/1). item(other). :- end_body(store).\n";
        var path = Write("first.pl", first);
        Assert.True(engine.ConsultFile(path).Success);
        engine.ConsultOrThrow(other, "other.pl");
        Assert.True(engine.Query("findall(X, store:item(X), [a,b,other])").Prove());
        Write("first.pl", ":- body(store). :- multifile(item/1). item(c). local(c). :- end_body(store).");
        Assert.True(engine.ConsultFile(path).Success);
        Assert.True(engine.Query("findall(X, store:local(X), [c]), findall(X, clause(store:local(X), true), [c])").Prove());
        Assert.True(
            engine.Query("findall(X, store:item(X), [other,c]), findall(X, clause(store:item(X), true), [other,c])").Prove()
        );
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void EmptyStaticDeclarationCanBeRefilledWhileAnEarlierReaderIsSuspended(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(":- module(store). :- end_module(store).\n", "interface.pl");
        void Load(string facts) =>
            engine.ConsultOrThrow($":- body(store). :- discontiguous(item/1). {facts} :- end_body(store).\n", "items.pl");

        Load("");
        var clauses = engine.Query("clause(store:item(X), true)");
        Assert.Empty(clauses.Solutions());
        Load("item(a). item(b).");
        using (var earlier = clauses.Solutions().GetEnumerator())
        {
            Assert.True(earlier.MoveNext());
            Assert.Equal("a", earlier.Current["X"].ToString());
            Load("");
            Load("item(c). item(c).");
            Assert.True(earlier.MoveNext());
            Assert.Equal("b", earlier.Current["X"].ToString());
            Assert.False(earlier.MoveNext());
        }

        Assert.Equal(["c", "c"], clauses.Solutions().Select(s => s["X"].ToString()));
    }

    private static PrologEngine GrammarClient(PrologLanguageMode mode)
    {
        var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(store). :- export(item//1). :- end_module(store).
            :- module(bridge). :- reexport(store, [item//1]). :- end_module(bridge).
            :- module(client). :- end_module(client).
            :- body(client).
            :- import(bridge).
            read_item(X) --> item(X).
            gather(X) :- phrase(read_item(X), [t]).
            :- end_body(client).

            """,
            "interfaces.pl"
        );
        return engine;
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ReconsultDynamicGrammarRetiresOnlyThatFilesClauses(PrologLanguageMode mode)
    {
        using var engine = GrammarClient(mode);
        var path = Write(
            "store.pl",
            ":- body(store). :- dynamic(item//1). item(a) --> [t]. item(b) --> [t]. :- end_body(store)."
        );
        Assert.True(engine.ConsultFile(path).Success);
        engine.ConsultOrThrow(":- body(store). :- dynamic(item//1). item(other) --> [t]. :- end_body(store).\n", "other.pl");
        Assert.True(engine.Query("asserta(store:(item(front) --> [t])), assertz(store:(item(back) --> [t]))").Prove());
        var query = engine.Query("client:gather(X)");
        using (var answers = query.Solutions().GetEnumerator())
        {
            Assert.True(answers.MoveNext());
            Assert.Equal("front", answers.Current["X"].ToString());
            Write("store.pl", ":- body(store). :- dynamic(item//1). item(c) --> [t]. :- end_body(store).");
            Assert.True(engine.ConsultFile(path).Success);
            List<string> rest = [];
            while (answers.MoveNext())
                rest.Add(answers.Current["X"].ToString());
            Assert.Equal(["a", "b", "other", "back"], rest);
        }
        Assert.Equal(["front", "other", "back", "c"], query.Solutions().Select(s => s["X"].ToString()));

        Write("store.pl", ":- body(store). :- dynamic(item//1). :- end_body(store).");
        Assert.True(engine.ConsultFile(path).Success);
        Assert.Equal(["front", "other", "back"], query.Solutions().Select(s => s["X"].ToString()));
        Assert.True(engine.Query("findall(X, clause(store:item(X,_,_),_), [front,other,back])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ReconsultDroppedGrammarDoesNotLeaveAStaleImport(PrologLanguageMode mode)
    {
        using var engine = GrammarClient(mode);
        var path = Write("store.pl", ":- body(store). item(a) --> [t]. item(b) --> [t]. :- end_body(store).");
        Assert.True(engine.ConsultFile(path).Success);
        var query = engine.Query("client:gather(X)");
        using (var answers = query.Solutions().GetEnumerator())
        {
            Assert.True(answers.MoveNext());
            Assert.Equal("a", answers.Current["X"].ToString());
            Write("store.pl", ":- body(store). unrelated --> [t]. :- end_body(store).");
            Assert.True(engine.ConsultFile(path).Success);
            Assert.True(answers.MoveNext());
            Assert.Equal("b", answers.Current["X"].ToString());
            Assert.False(answers.MoveNext());
        }

        Assert.False(engine.Query("current_predicate(client:item/3)").Prove());
        Assert.False(engine.Query("clause(store:item(_,_,_),_)").Prove());
        Assert.True(
            engine
                .Query("catch((client:gather(_), fail), error(Formal,_), Formal == existence_error(procedure,client:item/3))")
                .Prove()
        );
        Write("store.pl", ":- body(store). item(new) --> [t]. :- end_body(store).");
        Assert.True(engine.ConsultFile(path).Success);
        Assert.Equal(["new"], query.Solutions().Select(s => s["X"].ToString()));
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ReconsultMultifileGrammarCanRemoveItsLastContribution(PrologLanguageMode mode)
    {
        using var engine = GrammarClient(mode);
        const string body = ":- body(store). :- multifile(item//1). ";
        engine.ConsultOrThrow(body + "item(old) --> [t]. :- end_body(store).\n", "first.pl");
        engine.ConsultOrThrow(body + "item(other) --> [t]. :- end_body(store).\n", "second.pl");
        Assert.True(engine.Query("findall(X, client:gather(X), [old,other])").Prove());
        engine.ConsultOrThrow(body + ":- end_body(store).\n", "first.pl");
        Assert.Equal(["other"], engine.Query("client:gather(X)").Solutions().Select(s => s["X"].ToString()));
        Assert.True(engine.Query("findall(X, clause(store:item(X,_,_),_), [other])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ReconsultKeepsSuspendedClauseAnswersWhenTheRuleDisappears(PrologLanguageMode mode)
    {
        using var engine = GrammarClient(mode);
        engine.ConsultOrThrow(":- body(store). item(a) --> [t]. item(b) --> [t]. :- end_body(store).\n", "body.pl");
        var query = engine.Query("clause(store:item(X,_,_),_)");
        using (var answers = query.Solutions().GetEnumerator())
        {
            Assert.True(answers.MoveNext());
            Assert.Equal("a", answers.Current["X"].ToString());
            engine.ConsultOrThrow("", "body.pl");
            Assert.True(answers.MoveNext());
            Assert.Equal("b", answers.Current["X"].ToString());
            Assert.False(answers.MoveNext());
        }

        Assert.Empty(query.Solutions());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ReconsultKeepsAnExplicitlyDeclaredEmptyGrammar(PrologLanguageMode mode)
    {
        using var engine = GrammarClient(mode);
        engine.ConsultOrThrow(":- body(store). item(old) --> [t]. :- end_body(store).\n", "body.pl");
        engine.ConsultOrThrow(":- body(store). :- discontiguous(item//1). :- end_body(store).\n", "body.pl");
        Assert.True(engine.Query("current_predicate(client:item/3)").Prove());
        Assert.False(engine.Query("client:gather(_)").Prove());
        Assert.False(engine.Query("clause(store:item(_,_,_),_)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ReconsultPreservesNewerDefinitionsAndSkipsCleanupOnFailure(PrologLanguageMode mode)
    {
        using var engine = GrammarClient(mode);
        engine.ConsultOrThrow(":- body(store). item(old) --> [t]. :- end_body(store).\n", "first.pl");
        var failed = engine.ConsultText(":- body(absent). :- end_body(absent).\n", "first.pl");
        Assert.False(failed.Success);
        Assert.True(engine.Query("client:gather(old)").Prove());

        engine.ConsultOrThrow(":- body(store). item(new) --> [t]. :- end_body(store).\n", "second.pl");
        engine.ConsultOrThrow("", "first.pl");
        Assert.True(engine.Query("findall(X, client:gather(X), [new]), findall(X, clause(store:item(X,_,_),_), [new])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ReconsultInvalidLaterBodyPreservesRulesAndAllowsRepair(PrologLanguageMode mode)
    {
        using var engine = GrammarClient(mode);
        const string header = ":- body(store). :- dynamic(entry//1). :- multifile(part//1). ";
        const string end = " :- end_body(store).";
        const string original = "item(old) --> [t]. entry(old) --> [t]. part(old) --> [t].";
        var path = Write("store.pl", header + original + end);
        Assert.True(engine.ConsultFile(path).Success);
        engine.ConsultOrThrow(header + "part(other) --> [t]." + end + "\n", "other.pl");
        Assert.True(engine.Query("assertz(store:(entry(asserted) --> [t]))").Prove());
        var query = engine.Query("client:gather(X)");
        const string changed = "item(new) --> [t]. entry(new) --> [t]. part(new) --> [t].";
        Write("store.pl", header + changed + " leaked --> [t]." + end + "\n:- body(store). bad --> 42." + end);
        var rejected = engine.ConsultFile(path);
        Assert.Equal(CompilerDiagnosticIds.InvalidGrammarRule, Assert.Single(rejected.Diagnostics).Id);
        Assert.Equal(["old"], query.Solutions().Select(s => s["X"].ToString()));
        Assert.True(engine.Query("findall(X, clause(store:item(X,_,_),_), [old])").Prove());
        Assert.True(engine.Query("findall(X, store:phrase(entry(X),[t]), [old,asserted])").Prove());
        Assert.True(engine.Query("findall(X, store:phrase(part(X),[t]), [old,other])").Prove());
        Assert.False(engine.Query("current_predicate(store:leaked/2)").Prove());

        Write("store.pl", header + changed + end);
        Assert.True(engine.ConsultFile(path).Success);
        Assert.Equal(["new"], query.Solutions().Select(s => s["X"].ToString()));
        Assert.True(engine.Query("findall(X, store:phrase(entry(X),[t]), [asserted,new])").Prove());
        Assert.True(engine.Query("findall(X, store:phrase(part(X),[t]), [other,new])").Prove());
        Assert.False(engine.Query("current_predicate(store:leaked/2)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ReconsultSyntaxErrorDoesNotChangeTheModuleReader(PrologLanguageMode mode)
    {
        using var engine = GrammarClient(mode);
        engine.ConsultOrThrow(":- body(store). item(old) --> [t]. :- end_body(store).\n", "rules.pl");
        var rejected = engine.ConsultText(
            ":- body(store). :- op(500, xfy, leaked_op). item(new) --> [t]. :- end_body(store).\n'unterminated",
            "rules.pl"
        );
        Assert.Contains(rejected.Diagnostics, d => d.Id == DiagnosticIds.UnterminatedQuoted);
        Assert.True(engine.Query("client:gather(old)").Prove());
        Assert.False(engine.Query("store:current_op(_,_,leaked_op)").Prove());
        engine.ConsultOrThrow(":- body(store). item(fixed) --> [t]. :- end_body(store).\n", "rules.pl");
        Assert.True(engine.Query("client:gather(fixed)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ReconsultInvalidDeclarationDoesNotPublishEarlierClauses(PrologLanguageMode mode)
    {
        using var engine = GrammarClient(mode);
        engine.ConsultOrThrow(":- body(store). item(old) --> [t]. :- end_body(store).\n", "rules.pl");
        var rejected = engine.ConsultText(
            ":- body(store). item(new) --> [t]. :- dynamic(item//1). :- end_body(store).\n",
            "rules.pl"
        );
        Assert.Contains(rejected.Diagnostics, d => d.Id == CompilerDiagnosticIds.InvalidDynamicDeclaration);
        Assert.True(engine.Query("findall(X,client:gather(X),[old])").Prove());
        engine.ConsultOrThrow("", "rules.pl");
        Assert.False(engine.Query("current_predicate(client:item/3)").Prove());
    }

    [Fact]
    public void ReconsultRemovesOnlyAliasesStillOwnedByTheModule()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(":- module(words, [token//1,other//1]). token(old) --> [t]. other(old) --> [t].\n", "words.pl");
        engine.ConsultOrThrow("other(local) --> [t].\n", "user.pl");
        engine.ConsultOrThrow(":- module(words, []).\n", "words.pl");
        Assert.False(engine.Query("current_predicate(token/3)").Prove());
        Assert.True(engine.Query("phrase(other(local),[t])").Prove());
        engine.ConsultOrThrow(":- module(fresh, [token//1]). token(new) --> [t].\n", "fresh.pl");
        engine.ConsultOrThrow(":- module(words, [token//1]). token(late) --> [t].\n", "words.pl");
        Assert.True(engine.Query("phrase(token(new),[t])").Prove());
    }

    [Fact]
    public void IsoModuleClausesKeepActiveEnumerationAcrossReplacement()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(":- module(store). :- end_module(store).\n", "interface.pl");
        var path = Write("body.pl", ":- body(store). p(a). p(b). :- end_body(store).");
        Assert.True(engine.ConsultFile(path).Success);
        Write("body.pl", ":- body(store). p(c). :- end_body(store).");
        Assert.True(engine.Query($"findall(X,(clause(store:p(X),true),(X==a -> consult('{path}') ; true)),[a,b])").Prove());
        Assert.True(engine.Query("findall(X,store:p(X),[c]), findall(X,clause(store:p(X),true),[c])").Prove());
    }

    [Fact]
    public void IsoModuleVisibilityExcludesMultifileClausesConsultedDuringEnumeration()
    {
        var extra = Write("extra.pl", ":- body(store). :- multifile(p/1). p(c). :- end_body(store).");
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(
            $$"""
            :- module(store). :- export(p/1). :- end_module(store).
            :- body(store). :- multifile(p/1). p(a). p(b). :- end_body(store).
            check :-
                findall(X, (clause(store:p(X), true), (X == a -> consult('{{extra}}') ; true)), [a,b]),
                findall(Y, clause(store:p(Y), true), [a,b,c]).
            """ + "\n",
            "initial.pl"
        );
        Assert.True(engine.Query("check").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void AssertedRuleBodyContextFollowsTheClauseQualifier(PrologLanguageMode mode)
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "iso_module_assertions.pl"));
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(program, "assertions.pl");
        Assert.True(engine.Query("caller:verify").Prove());
    }

    [Theory]
    [InlineData("p.")]
    [InlineData("p(X).")]
    [InlineData("p(X), (true; \\+ p(X)).")]
    [InlineData("p(X) -> p(X); fail.")]
    [InlineData("p(X) *-> p(X); fail.")]
    [InlineData("bagof(X, Y^p(X), L).")]
    [InlineData("maplist(p, Xs).")]
    [InlineData("assertz((p(X) :- p(X))).")]
    [InlineData("retractall(p(X)).")]
    [InlineData("other:p(X).")]
    public void UserModuleResolutionReusesUnchangedSyntax(string source)
    {
        var term = Assert.Single(TermReader.ReadProgram(source).Clauses);
        var resolver = new ModuleResolver(new ModuleTable(), ModuleTable.UserModule, [new("p", 0), new("p", 1)]);

        Assert.Same(term, resolver.ResolveGoal(term));
        Assert.Same(term, resolver.ResolveHead(term));
    }

    [Fact]
    public void ResolutionCopiesChangedBranchesWithoutMutatingSharedSyntax()
    {
        var term = Assert.IsType<CompoundTerm>(Assert.Single(TermReader.ReadProgram("once((p(X), other:q(X))).").Clauses));
        var originalGoals = Assert.IsType<CompoundTerm>(term.Arguments[0]);
        var originalCall = Assert.IsType<CompoundTerm>(originalGoals.Arguments[0]);
        var resolver = new ModuleResolver(new ModuleTable(), "local", [new("p", 1)]);

        var resolved = Assert.IsType<CompoundTerm>(resolver.ResolveGoal(term));
        var goals = Assert.IsType<CompoundTerm>(resolved.Arguments[0]);
        var call = Assert.IsType<CompoundTerm>(goals.Arguments[0]);

        Assert.NotSame(term, resolved);
        Assert.Equal("once", resolved.Name);
        Assert.Equal(":", call.Name);
        Assert.Equal("local", Assert.IsType<AtomTerm>(call.Arguments[0]).Name);
        Assert.Same(originalCall, call.Arguments[1]);
        Assert.Equal(originalCall.Span, call.Span);
        Assert.Equal(originalGoals.Span, goals.Span);
        Assert.Equal(term.Span, resolved.Span);
        Assert.Same(originalGoals.Arguments[1], goals.Arguments[1]);
        Assert.Equal("p", originalCall.Name);
        Assert.Same(originalGoals, term.Arguments[0]);
        Assert.Same(term, new ModuleResolver(new ModuleTable(), ModuleTable.UserModule, [new("p", 1)]).ResolveGoal(term));
    }

    [Fact]
    public void ControlResolutionCopiesThroughTheLastChangeAndSharesTheRemainingGoals()
    {
        var term = Assert.Single(TermReader.ReadProgram("true, p, fail, p, true, fail.").Clauses);
        var resolver = new ModuleResolver(new ModuleTable(), "local", [new("p", 0)]);
        var original = term;
        var resolved = resolver.ResolveGoalTerm(term);

        for (var i = 0; i < 4; i++)
        {
            var before = Assert.IsType<CompoundTerm>(original);
            var after = Assert.IsType<CompoundTerm>(resolved);
            Assert.NotSame(before, after);
            Assert.Equal(before.Span, after.Span);
            Assert.Equal(before.NameSpan, after.NameSpan);
            Assert.Equal(",", after.Name);
            if (i is 1 or 3)
            {
                var call = Assert.IsType<CompoundTerm>(after.Arguments[0]);
                Assert.Equal(":", call.Name);
                Assert.Equal("local", Assert.IsType<AtomTerm>(call.Arguments[0]).Name);
                Assert.Same(before.Arguments[0], call.Arguments[1]);
            }
            else
            {
                Assert.Same(before.Arguments[0], after.Arguments[0]);
            }

            original = before.Arguments[1];
            resolved = after.Arguments[1];
        }

        Assert.Same(original, resolved);
    }

    [Fact]
    public void ControlResolutionVisitsEachReservedNameOnceWhenOnlyTheFinalCallChanges()
    {
        var term = Assert.Single(TermReader.ReadProgram("'$first', ('$second' -> true ; '$last').").Clauses);
        List<string> visited = [];
        var resolver = new ModuleResolver(
            new ModuleTable(),
            "local",
            [new("$last", 0)],
            reservedName: goal => visited.Add(Assert.IsType<AtomTerm>(goal).Name)
        );

        var resolved = Assert.IsType<CompoundTerm>(resolver.ResolveGoal(term));
        var choice = Assert.IsType<CompoundTerm>(resolved.Arguments[1]);
        Assert.Equal(ModuleTable.QualifiedName("local", "$last"), Assert.IsType<AtomTerm>(choice.Arguments[1]).Name);
        Assert.Equal(["$first", "$second", "$last"], visited);
    }

    [Fact]
    public void MetaArgumentCopyPreservesOrdinaryArgumentsAroundTheChangedGoal()
    {
        var term = Assert.IsType<CompoundTerm>(Assert.Single(TermReader.ReadProgram("findall(X, p(X), Results).").Clauses));
        var resolver = new ModuleResolver(new ModuleTable(), "local", [new("p", 1)]);

        var resolved = Assert.IsType<CompoundTerm>(resolver.ResolveGoal(term));

        Assert.Equal("findall", resolved.Name);
        Assert.Same(term.Arguments[0], resolved.Arguments[0]);
        var qualified = Assert.IsType<CompoundTerm>(resolved.Arguments[1]);
        Assert.Equal(":", qualified.Name);
        Assert.Equal("local", Assert.IsType<AtomTerm>(qualified.Arguments[0]).Name);
        Assert.Same(term.Arguments[1], qualified.Arguments[1]);
        Assert.Same(term.Arguments[2], resolved.Arguments[2]);
        Assert.Equal("p", Assert.IsType<CompoundTerm>(term.Arguments[1]).Name);
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void InterfaceReaderDirectivesOnlyAffectBodies(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var loaded = engine.ConsultText(
            """
            :- module(words).
            :- set_prolog_flag(double_quotes, atom).
            :- set_prolog_flag(char_conversion, on).
            :- char_conversion(a, b).
            :- export(a/0).
            :- op(500, xfx, export).
            :- end_module(words).
            :- body(words).
            'a'.
            a.
            text("ok").
            :- end_body(words).
            """ + "\n",
            "interface-reader.pl"
        );
        Assert.Empty(loaded.Diagnostics);
        Assert.True(engine.Query("predicate_property(words:a, exported)").Prove());
        Assert.False(engine.Query("predicate_property(words:b, exported)").Prove());
        Assert.True(engine.Query("words:b, words:text(ok)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void InterfaceOperatorsCannotParseLaterInterfaceTerms(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var loaded = engine.ConsultText(
            """
            :- module(words).
            :- op(500, xfy, join).
            :- export(a join b).
            :- end_module(words).
            """ + "\n",
            "interface-operator.pl"
        );
        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id.StartsWith("DPL0", StringComparison.Ordinal));
    }

    private readonly string _directory = Directory.CreateTempSubdirectory("dotprolog-modules-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Write(string name, string source)
    {
        var path = System.IO.Path.Combine(_directory, name);
        File.WriteAllText(path, source + "\n");
        return path.Replace("\\", "/", StringComparison.Ordinal);
    }

    /// <summary>Consults a file and runs its goals, so that use_module has a directory to look in.</summary>
    private static string RunFile(string path)
    {
        var output = new StringWriter();
        using var engine = new PrologEngine { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultFile(path);
        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        return output.ToString();
    }

    [Fact]
    public void APredicateTheExportListOmitsIsLocalToItsModule()
    {
        // The point of the whole feature: shapes has its own helper/1 and so does the file that uses
        // it, and neither can see the other's.
        Write(
            "shapes.pl",
            """
            :- module(shapes, [describe/1]).

            describe(N) :- helper(N).

            helper(N) :- write(from_shapes(N)).
            """ + "\n"
        );

        var main = Write(
            "main.pl",
            """
            :- use_module(shapes).

            helper(N) :- write(from_main(N)).

            :- initialization((describe(1), nl, helper(2), nl)).
            """ + "\n"
        );

        Assert.Equal("from_shapes(1)\nfrom_main(2)\n", RunFile(main));
    }

    [Fact]
    public void AnExportedPredicateIsCallableByItsPlainName()
    {
        var path = Write(
            "exported.pl",
            """
            :- module(exported, [square/2]).

            square(N, S) :- S is N * N.

            :- initialization((square(3, S), write(S), nl)).
            """ + "\n"
        );

        Assert.Equal("9\n", RunFile(path));
    }

    [Fact]
    public void ALocalPredicateIsNotCallableByItsPlainNameFromAnotherModule()
    {
        Write(
            "hidden.pl",
            """
            :- module(hidden, [visible/0]).

            visible :- write(yes).

            secret :- write(no).
            """ + "\n"
        );
        var path = Write(
            "caller.pl",
            """
            :- use_module(hidden).

            :- initialization(catch((secret, write(reached)), error(existence_error(procedure, PI), _), (write(PI), nl))).
            """ + "\n"
        );

        Assert.Equal("secret/0\n", RunFile(path));
    }

    [Fact]
    public void AnInitializationGoalCallsThePredicatesOfTheModuleThatDeclaresIt()
    {
        // SWI-Prolog's behaviour: the goal runs in the module it is written in. Left unresolved it
        // was looked up in user, so a program in module form could not start.
        var path = Write(
            "hidden.pl",
            """
            :- module(hidden, [visible/0]).

            visible :- write(yes).

            secret :- write(no).

            :- initialization((secret, nl)).
            """ + "\n"
        );

        Assert.Equal("no\n", RunFile(path));
    }

    [Fact]
    public void QualifyingReachesAPredicateTheExportListOmits()
    {
        Write(
            "library.pl",
            """
            :- module(library, []).

            internal(reached).
            """ + "\n"
        );

        var main = Write(
            "main.pl",
            """
            :- use_module(library).
            :- initialization((library:internal(X), write(X), nl)).
            """ + "\n"
        );

        Assert.Equal("reached\n", RunFile(main));
    }

    [Fact]
    public void ImportingByNameTakesOnlyWhatIsListed()
    {
        Write(
            "pair.pl",
            """
            :- module(pair, [first/1, second/1]).

            first(1).
            second(2).
            """ + "\n"
        );

        var main = Write(
            "main.pl",
            """
            :- use_module(pair, [first/1]).

            :- initialization((first(A), write(A), nl)).
            """ + "\n"
        );

        Assert.Equal("1\n", RunFile(main));
    }

    [Fact]
    public void ASelectedImportMustBeExported()
    {
        Write(
            "library.pl",
            """
            :- module(library, [visible/0]).
            visible.
            hidden.
            """ + "\n"
        );
        var main = Write("main.pl", ":- use_module(library, [hidden/0]).\n");

        using var engine = new PrologEngine { Output = TextWriter.Null };
        var loaded = engine.ConsultFile(main);

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidModuleImport);
    }

    [Fact]
    public void ASelectedImportMustContainPredicateIndicators()
    {
        Write(
            "library.pl",
            """
            :- module(library, [visible/0]).
            visible.
            """ + "\n"
        );
        var main = Write("main.pl", ":- use_module(library, [visible]).\n");

        using var engine = new PrologEngine { Output = TextWriter.Null };
        var loaded = engine.ConsultFile(main);

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidModuleImport);
    }

    [Fact]
    public void ConflictingImportsAreReported()
    {
        Write("first.pl", ":- module(first, [item/1]).\nitem(first).\n");
        Write("second.pl", ":- module(second, [item/1]).\nitem(second).\n");
        var main = Write(
            "main.pl",
            """
            :- module(main, []).
            :- use_module(first).
            :- use_module(second).
            """ + "\n"
        );

        using var engine = new PrologEngine { Output = TextWriter.Null };
        var loaded = engine.ConsultFile(main);

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidModuleImport);
    }

    [Fact]
    public void AModuleDeclarationMustBeFirst()
    {
        var path = Write(
            "late.pl",
            """
            before.
            :- module(late, [before/0]).
            """ + "\n"
        );

        using var engine = new PrologEngine { Output = TextWriter.Null };
        var loaded = engine.ConsultFile(path);

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidModuleDeclaration);
    }

    [Fact]
    public void AModuleTextCannotDeclareTwoModules()
    {
        var path = Write(
            "duplicate.pl",
            """
            :- module(first, []).
            :- module(second, []).
            """ + "\n"
        );

        using var engine = new PrologEngine { Output = TextWriter.Null };
        var loaded = engine.ConsultFile(path);

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidModuleDeclaration);
    }

    [Fact]
    public void AModuleSeesTheStandardLibrary()
    {
        var path = Write(
            "uses-library.pl",
            """
            :- module(uses_library, [go/0]).

            go :- length([a, b, c], N), atom_length(hello, M), Total is N + M, write(Total), nl.

            :- initialization(go).
            """ + "\n"
        );

        Assert.Equal("8\n", RunFile(path));
    }

    [Fact]
    public void AClosurePassedToALibraryPredicateResolvesInItsOwnModule()
    {
        // maplist/3 lives in the library, so the closure it calls has to carry the module it came
        // from. Without that, double/2 would be looked for in user and not found.
        var path = Write(
            "closures.pl",
            """
            :- module(closures, [go/0]).

            go :- maplist(double, [1, 2, 3], L), write(L), nl.

            double(X, Y) :- Y is X * 2.

            :- initialization(go).
            """ + "\n"
        );

        Assert.Equal("[2,4,6]\n", RunFile(path));
    }

    [Fact]
    public void AGoalPassedToFindallResolvesInItsOwnModule()
    {
        var path = Write(
            "collects.pl",
            """
            :- module(collects, [go/0]).

            go :- findall(X, item(X), L), write(L), nl.

            item(a).
            item(b).

            :- initialization(go).
            """ + "\n"
        );

        Assert.Equal("[a,b]\n", RunFile(path));
    }

    [Fact]
    public void AGoalBuiltAtRunTimeResolvesInItsOwnModule()
    {
        var path = Write(
            "meta.pl",
            """
            :- module(meta, [go/0]).

            go :- G = local(x), call(G).

            local(X) :- write(ran(X)), nl.

            :- initialization(go).
            """ + "\n"
        );

        Assert.Equal("ran(x)\n", RunFile(path));
    }

    [Fact]
    public void ADeclaredMetaPredicateResolvesItsGoalArgument()
    {
        Write(
            "runner.pl",
            """
            :- module(runner, [twice/1]).
            :- meta_predicate twice(0).

            twice(G) :- call(G), call(G).
            """ + "\n"
        );

        var main = Write(
            "main.pl",
            """
            :- use_module(runner).

            :- initialization(twice(write(x))).
            """ + "\n"
        );

        Assert.Equal("xx", RunFile(main));
    }

    [Fact]
    public void ADynamicPredicateInAModuleIsLocalToIt()
    {
        Write(
            "store.pl",
            """
            :- module(store, [put/1, all/1]).
            :- dynamic fact/1.

            put(X) :- assertz(fact(X)).
            all(L) :- findall(X, fact(X), L).
            """ + "\n"
        );

        var main = Write(
            "main.pl",
            """
            :- use_module(store).
            :- dynamic fact/1.

            :- initialization((assertz(fact(mine)), put(theirs), all(L), write(L), nl, findall(X, fact(X), M), write(M), nl)).
            """ + "\n"
        );

        Assert.Equal("[theirs]\n[mine]\n", RunFile(main));
    }

    [Fact]
    public void AnExportedDynamicPredicateIsOneDatabaseUnderBothNames()
    {
        // Aliasing an exported dynamic predicate has to share the clause list, not just the entry
        // address, or asserting through the plain name would build a second, invisible database.
        Write(
            "notes.pl",
            """
            :- module(notes, [note/1, all_notes/1]).
            :- dynamic note/1.

            all_notes(L) :- findall(X, note(X), L).
            """ + "\n"
        );

        var main = Write(
            "main.pl",
            """
            :- use_module(notes).

            :- initialization((
                 assertz(note(one)),
                 notes:assertz(note(two)),
                 all_notes(L), write(L), nl,
                 findall(X, note(X), M), write(M), nl)).
            """ + "\n"
        );

        Assert.Equal("[one,two]\n[one,two]\n", RunFile(main));
    }

    [Fact]
    public void AGrammarRuleIsExportedAsItsCompiledPredicate()
    {
        Write(
            "grammar.pl",
            """
            :- module(grammar, [digits//1]).

            digits([D|T]) --> [D], digits(T).
            digits([D])   --> [D].
            """ + "\n"
        );

        var main = Write(
            "main.pl",
            """
            :- use_module(grammar).

            :- initialization((phrase(digits(D), [1, 2]), write(D), nl)).
            """ + "\n"
        );

        Assert.Equal("[1,2]\n", RunFile(main));
    }

    [Theory]
    [InlineData("dynamic")]
    [InlineData("multifile")]
    [InlineData("discontiguous")]
    public void AGrammarRuleIndicatorIsAcceptedByPredicateDeclarations(string declaration)
    {
        var path = Write(
            $"{declaration}.pl",
            $$"""
            :- {{declaration}} token//1.

            token(X) --> [X].

            :- initialization((phrase(token(a), [a]), write(ok), nl)).
            """ + "\n"
        );

        Assert.Equal("ok\n", RunFile(path));
    }

    [Theory]
    [InlineData("dynamic")]
    [InlineData("multifile")]
    [InlineData("discontiguous")]
    public void AMalformedGrammarRuleIndicatorIsReportedByPredicateDeclarations(string declaration)
    {
        var path = Write($"{declaration}-bad.pl", $":- {declaration} token//-1.\n");

        using var engine = new PrologEngine { Output = TextWriter.Null };
        var loaded = engine.ConsultFile(path);

        Assert.False(loaded.Success);
    }

    [Fact]
    public void AFileIsLoadedOnlyOnceHoweverManyTimesItIsUsed()
    {
        Write(
            "counter.pl",
            """
            :- module(counter, [tick/0]).

            tick :- write(tick).

            :- initialization((write(loaded), nl)).
            """ + "\n"
        );

        Write(
            "middle.pl",
            """
            :- module(middle, [go/0]).
            :- use_module(counter).

            go :- tick.
            """ + "\n"
        );

        var main = Write(
            "main.pl",
            """
            :- use_module(counter).
            :- use_module(middle).

            :- initialization((go, nl)).
            """ + "\n"
        );

        Assert.Equal("loaded\ntick\n", RunFile(main));
    }

    [Fact]
    public void AFileWithNoModuleDeclarationKeepsItsPlainNames()
    {
        var path = Write(
            "plain.pl",
            """
            helper(X) :- write(X).

            :- initialization((helper(unqualified), nl)).
            """ + "\n"
        );

        Assert.Equal("unqualified\n", RunFile(path));
    }

    [Fact]
    public void AMissingModuleFileIsReported()
    {
        var path = Write("missing.pl", ":- use_module(nowhere).\n");

        using var engine = new PrologEngine { Output = TextWriter.Null };
        var loaded = engine.ConsultFile(path);

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.ModuleNotFound);
    }

    [Fact]
    public void AMalformedExportListIsReported()
    {
        var path = Write("bad.pl", ":- module(bad, [oops]).\n");

        using var engine = new PrologEngine { Output = TextWriter.Null };
        var loaded = engine.ConsultFile(path);

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidModuleDeclaration);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoInterfacesAndBodiesPrepareImportsBeforeExecution(PrologLanguageMode mode)
    {
        const string source = """
            :- module(values).
            :- export(value/1).
            :- end_module(values).

            :- module(client).
            :- export(run/0).
            :- end_module(client).

            :- body(values).
            value(ok).
            :- end_body(values).

            :- body(client).
            :- import(values, value/1).
            run :- value(X), write(X).
            :- initialization(run).
            :- end_body(client).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "iso-modules.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("ok", output.ToString());
    }

    [Fact]
    public void IsoModuleMarkersMustBePairedAndOrdered()
    {
        const string source = """
            :- body(missing).
            p.
            :- end_body(other).
            """;

        using var engine = new PrologEngine { Output = TextWriter.Null };
        var loaded = engine.ConsultText(source + "\n", "bad-iso-modules.pl");

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidIsoModuleText);
    }

    [Fact]
    public void AnIsoBodyRequiresItsPreviouslyLoadedInterface()
    {
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = TextWriter.Null };

        var loaded = engine.ConsultText(
            """
            :- body(missing).
            p.
            :- end_body(missing).
            """ + "\n",
            "missing-interface.pl"
        );

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidIsoModuleText);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoBodyImportsCanFollowSeparateInterfacesAndClauses(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(origin). :- export((p/0, q/0)). :- metapredicate(observe(:,*)). :- end_module(origin).
            :- module(bridge). :- reexport(origin). :- end_module(bridge).
            :- module(client). :- end_module(client).
            :- body(client). check :- p, observe(q, A), A == client:q, call(A). q. :- end_body(client).
            """ + "\n",
            "interfaces.pl"
        );
        engine.ConsultOrThrow(":- body(client). :- import(bridge, [p/0,observe/2]). :- end_body(client).\n", "client.pl");
        engine.ConsultOrThrow(":- body(origin). p. :- end_body(origin).\n", "first.pl");
        engine.ConsultOrThrow(":- body(origin). q. observe(G,G). :- end_body(origin).\n", "second.pl");
        Assert.True(engine.Query("client:check").Prove());
        engine.ConsultOrThrow(":- import(bridge, p/0). plain :- p.\n", "plain.pl");
        Assert.True(engine.Query("plain, predicate_property(p, imported_from(bridge))").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoDirectExportsCannotBeSuppliedByAnotherInterface(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(base). :- export([p/0,q/1]). :- end_module(base).
            :- module(client). :- export(p/0). :- metapredicate(q(:)). :- end_module(client).
            """ + "\n",
            "exports.pl"
        );
        var imported = engine.ConsultText(":- body(client). :- import(base). :- end_body(client).\n", "imports.pl");
        Assert.Equal(2, imported.Diagnostics.Count);
        Assert.All(imported.Diagnostics, d => Assert.Equal(CompilerDiagnosticIds.InvalidIsoModuleText, d.Id));
        Assert.True(engine.Program.Modules.TryGet("client", out var client));
        Assert.Empty(client!.Imports);
        var reexport = engine.ConsultText(":- module(conflict). :- reexport(base). :- export(p/0). :- end_module(conflict).\n");
        Assert.Equal(CompilerDiagnosticIds.InvalidIsoModuleText, Assert.Single(reexport.Diagnostics).Id);
        engine.ConsultOrThrow(":- body(client). p. q(_). :- end_body(client).\n", "client.pl");
        Assert.True(engine.Query("client:p, client:q(true)").Prove());
    }

    [Theory]
    [InlineData(":- body(user). first. :- end_body(user).")]
    [InlineData("first.")]
    public void IsoUserInterfaceMustPrecedeAllUserText(string body)
    {
        const string declaration = ":- module(user). :- end_module(user).\n";
        foreach (var mode in new[] { PrologLanguageMode.Modern, PrologLanguageMode.StrictIso })
        {
            using var same = new PrologEngine(mode);
            var result = same.ConsultText(body + "\n" + declaration);
            Assert.Equal(CompilerDiagnosticIds.InvalidIsoModuleText, Assert.Single(result.Diagnostics).Id);
            using var separate = new PrologEngine(mode);
            separate.ConsultOrThrow(body + "\n", "user.pl");
            var later = separate.ConsultText(declaration);
            Assert.Equal(CompilerDiagnosticIds.InvalidIsoModuleText, Assert.Single(later.Diagnostics).Id);
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoDuplicateInterfaceLeavesTheOriginalReaderAndExportsIntact(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(":- module(words). :- op(500,xfx,joins). :- export(pair/1). :- end_module(words).\n", "words.pl");
        var duplicate = engine.ConsultText(":- module(words). :- export(extra/0). :- end_module(words).\n");
        Assert.Equal(CompilerDiagnosticIds.InvalidIsoModuleText, Assert.Single(duplicate.Diagnostics).Id);
        Assert.False(new ModuleTable(engine.Program.Modules).Exports("words", new("extra", 0)));
        engine.ConsultOrThrow(":- body(words). pair(a joins b). :- end_body(words).\n", "pairs.pl");
        Assert.True(engine.Query("words:pair(joins(a,b))").Prove());
    }

    [Theory]
    [InlineData("import(9, p/0)")]
    [InlineData("import([base|base])")]
    [InlineData("import(base, [p/0|q/0])")]
    [InlineData("export(p/0)")]
    [InlineData("metapredicate(run(:))")]
    [InlineData("reexport(base)")]
    public void IsoBodyRejectsMalformedOrMisplacedDirectivesBeforeExecution(string directive)
    {
        const string prefix = ":- module(base). :- export([p/0,q/0]). :- end_module(base).\n:- body(user). :- ";
        ArgumentNullException.ThrowIfNull(directive);
        foreach (var mode in new[] { PrologLanguageMode.Modern, PrologLanguageMode.StrictIso })
        {
            using var engine = new PrologEngine(mode);
            var result = engine.ConsultText(prefix + directive + ". :- end_body(user).\n", "bad.pl");
            var diagnostic = Assert.Single(result.Diagnostics);
            Assert.Equal(CompilerDiagnosticIds.InvalidIsoModuleText, diagnostic.Id);
            Assert.InRange(diagnostic.Span.Start, prefix.Length, prefix.Length + directive.Length - 1);
            Assert.True(engine.Program.Modules.TryGet("user", out var user));
            Assert.Empty(user!.Imports);
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoBodyImportsSurviveConflictingLaterDefinitions(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(provider). :- export(p/1). :- end_module(provider).
            :- body(provider). p(original). :- end_body(provider).
            :- import(provider).
            """ + "\n",
            "source.pl"
        );
        foreach (var text in new[] { "p(replacement).", ":- dynamic(p/1).", ":- body(user). p(replacement). :- end_body(user)." })
        {
            var rejected = engine.ConsultText(text + "\n", "collision.pl");
            var error = Assert.Single(rejected.Diagnostics);
            Assert.Equal(CompilerDiagnosticIds.InvalidIsoModuleText, error.Id);
            Assert.Equal(text.IndexOf('p', StringComparison.Ordinal), error.Span.Start);
            Assert.True(engine.Query("findall(X,p(X),[original]), predicate_property(p(_), imported_from(provider))").Prove());
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoBodyReaderStateAccumulatesAcrossConsultations(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(":- module(words). :- op(500,xfx,joins). :- end_module(words).\n", "interface.pl");
        engine.ConsultOrThrow(
            """
            :- body(words).
            first(a joins b).
            :- set_prolog_flag(double_quotes,atom).
            :- set_prolog_flag(char_conversion,on).
            :- char_conversion(x,y).
            :- end_body(words).
            """ + "\n",
            "first.pl"
        );
        engine.ConsultOrThrow("outside(x,\"ok\").\n", "plain.pl");
        engine.ConsultOrThrow(":- body(words). later(x joins \"ok\"). :- end_body(words).\n", "next.pl");
        Assert.True(engine.Query("words:first(joins(a,b)), words:later(joins(y,ok)), outside(x,[o,k])").Prove());
    }

    [Fact]
    public void AnInterfaceAndItsBodyMayBePreparedFromSeparateModuleTexts()
    {
        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var interfaceLoaded = engine.ConsultText(
            """
            :- module(separate).
            :- export(value/1).
            :- end_module(separate).
            """ + "\n",
            "separate-interface.pl"
        );
        var bodyLoaded = engine.ConsultText(
            """
            :- body(separate).
            value(ok).
            :- initialization((value(X), write(X))).
            :- end_body(separate).
            """ + "\n",
            "separate-body.pl"
        );

        Assert.Empty(interfaceLoaded.Diagnostics);
        Assert.Empty(bodyLoaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("ok", output.ToString());
    }

    [Fact]
    public void AModuleBodyCanBeEmbeddedInTheUserBodyWithoutLeakingReaderState()
    {
        const string source = """
            :- module(nested).
            :- export(value/1).
            :- op(500, xfx, likes).
            :- end_module(nested).

            :- body(user).
            before(user).
            :- body(nested).
            value(alice likes bob).
            :- end_body(nested).
            after(user).
            :- initialization((before(B), after(A), nested:value(V), write(B-A-V))).
            :- end_body(user).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "nested-user-body.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("user-user-likes(alice,bob)", output.ToString());
    }

    [Fact]
    public void UnbracketedModuleTextBelongsToUserAndInterfacesMayFollowOtherBodies()
    {
        const string source = """
            before(user).

            :- module(first).
            :- export(one/0).
            :- end_module(first).
            :- body(first).
            one.
            :- end_body(first).

            :- module(second).
            :- export(two/0).
            :- end_module(second).
            :- body(second).
            two.
            :- end_body(second).

            after(user).
            :- initialization((before(B), after(A), first:one, second:two, write(B-A))).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "mixed-module-text.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("user-user", output.ToString());
    }

    [Fact]
    public void MetapredicateDeclarationsExportTheirDefinedProcedures()
    {
        const string source = """
            :- module(runner).
            :- metapredicate(run(:)).
            :- end_module(runner).

            :- module(client).
            :- export(go/0).
            :- end_module(client).

            :- body(runner).
            run(Goal) :- call(Goal).
            :- end_body(runner).

            :- body(client).
            :- import(runner, run/1).
            local :- write(ok).
            go :- run(local).
            :- initialization(go).
            :- end_body(client).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "metapredicate-export.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("ok", output.ToString());
    }

    [Theory]
    [InlineData("true/0")]
    [InlineData("!/0")]
    public void AnIsoInterfaceCannotExportAPredefinedProcedure(string indicator)
    {
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = TextWriter.Null };
        var loaded = engine.ConsultText(
            $"""
            :- module(invalid).
            :- export({indicator}).
            :- end_module(invalid).
            """ + "\n",
            "invalid-export.pl"
        );

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidIsoModuleText);
    }

    [Theory]
    [InlineData(":- op(1300, xfx, bad).")]
    [InlineData(":- char_conversion(ab, c).")]
    [InlineData(":- set_prolog_flag(bounded, false).")]
    [InlineData(":- metapredicate(once(:)).")]
    [InlineData(":- export(h//(-1)).")]
    public void AnIsoInterfaceRejectsInvalidDeclarations(string declaration)
    {
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = TextWriter.Null };
        var loaded = engine.ConsultText(
            $"""
            :- module(invalid).
            {declaration}
            :- end_module(invalid).
            """ + "\n",
            "invalid-interface.pl"
        );

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidIsoModuleText);
    }

    [Fact]
    public void AnIsoBodyRejectsQualifiedAndPredefinedClauseHeads()
    {
        const string source = """
            :- module(invalid).
            :- end_module(invalid).
            :- body(invalid).
            invalid:p.
            true.
            :- end_body(invalid).
            """;

        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = TextWriter.Null };
        var loaded = engine.ConsultText(source + "\n", "invalid-body-heads.pl");

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.InvalidIsoModuleText);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleReflectionKeepsTheInterfacesPresentAtEntry(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(":- module(ready). :- end_module(ready).\n", "ready.pl");
        var query = engine.Query("current_module(M)");
        using (var answers = query.Solutions().GetEnumerator())
        {
            Assert.True(answers.MoveNext());
            Assert.Equal("user", answers.Current["M"].ToString());
            engine.ConsultOrThrow(":- module(later). :- end_module(later).\n", "later.pl");
            Assert.True(answers.MoveNext());
            Assert.Equal("ready", answers.Current["M"].ToString());
            Assert.False(answers.MoveNext());
        }

        Assert.Equal(["user", "ready", "later"], query.Solutions().Select(answer => answer["M"].ToString()));
        Assert.Single(engine.Query("current_module(ready)").Solutions());
        Assert.False(engine.Query("current_module(absent)").Prove());
        Assert.True(engine.Query("catch((current_module(a:b), fail), error(type_error(atom, a:b), _), true)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleReflectionExcludesLaterImportPathsUntilTheNextCall(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(origin). :- export(p/1). :- end_module(origin).
            :- module(bridge). :- reexport(origin). :- end_module(bridge).
            :- module(client). :- end_module(client).
            :- body(origin). p(value). :- end_body(origin).
            :- body(client). :- import(origin). :- end_body(client).

            """,
            "initial.pl"
        );
        var query = engine.Query("predicate_property(client:p(X), P), var(X)");
        using (var answers = query.Solutions().GetEnumerator())
        {
            Assert.True(answers.MoveNext());
            Assert.Equal("static", answers.Current["P"].ToString());
            engine.ConsultOrThrow(":- body(client). :- import(bridge). :- end_body(client).\n", "more.pl");
            List<string> remaining = [];
            while (answers.MoveNext())
            {
                remaining.Add(answers.Current["P"].ToString());
            }

            Assert.Equal(["public", "imported_from(origin)", "defined_in(origin)"], remaining);
        }

        Assert.True(engine.Query("findall(M, predicate_property(client:p(_), imported_from(M)), [origin,bridge])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoModuleReflectionKeepsPlainPropertiesAcrossAbolition(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        Assert.True(engine.Query("assertz(temporary(value))").Prove());
        Assert.True(
            engine
                .Query(
                    """
                    findall(P, (predicate_property(temporary(X), P), var(X),
                                (P == dynamic -> abolish(temporary/1) ; true)),
                            [dynamic, public, defined_in(user)]),
                    \+ predicate_property(temporary(_), _)
                    """
                )
                .Prove()
        );
    }

    [Fact]
    public void IsoModuleReflectionUsesTheCallingModulesVisibleDatabase()
    {
        const string source = """
            :- module(values).
            :- export(item/1).
            :- end_module(values).

            :- module(client).
            :- export(run/0).
            :- end_module(client).

            :- body(values).
            :- dynamic(item/1).
            item(one).
            hidden(local).
            :- end_body(values).

            :- body(client).
            :- import(values, item/1).
            run :-
                findall(P, predicate_property(item(_), P), Properties),
                write(Properties), nl,
                findall(PI, current_predicate(PI), Predicates),
                write(Predicates), nl,
                findall(M, current_module(M), Modules),
                write(Modules).
            :- initialization(run).
            :- end_body(client).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "iso-reflection.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal(
            "[dynamic,public,imported_from(values),defined_in(values)]\n[run/0,item/1]\n[user,values,client]",
            output.ToString()
        );
    }

    [Fact]
    public void CurrentModuleRequiresAnAtomWhenBound() =>
        Assert.Equal("type_error(atom,42)", PrologTestHost.RunGoal("catch(current_module(42), error(E, _), write(E))"));

    [Fact]
    public void IsoInterfacesGiveEachModuleItsOwnReaderAndFlagState()
    {
        const string source = """
            :- module(words).
            :- export(show/0).
            :- op(500, xfx, likes).
            :- set_prolog_flag(double_quotes, chars).
            :- end_module(words).

            :- module(codes).
            :- export(show_codes/0).
            :- end_module(codes).

            :- body(words).
            relation(alice likes bob).
            text("ab").
            show :-
                relation(R), text(T),
                current_op(500, xfx, likes),
                current_prolog_flag(double_quotes, Q),
                read_term(Input, []),
                write(R-T-Q-Input), nl.
            :- initialization(show).
            :- end_body(words).

            :- body(codes).
            text_codes("ab").
            show_codes :-
                text_codes(T),
                ( current_op(_, _, likes) -> O = leaked ; O = no_likes ),
                current_prolog_flag(double_quotes, Q),
                words:current_prolog_flag(double_quotes, WQ),
                write(T-O-Q-WQ).
            :- initialization(show_codes).
            :- end_body(codes).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso)
        {
            Output = output,
            Input = new StringReader("alice likes bob.\n"),
        };

        var loaded = engine.ConsultText(source + "\n", "iso-reader-state.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("alice likes bob-[a,b]-chars-(alice likes bob)\n[a,b]-no_likes-chars-chars", output.ToString());
        Assert.False(engine.Program.Operators.IsOperator("likes"));
        Assert.Equal(DoubleQuotesMode.Chars, engine.Program.Flags.DoubleQuotes);
    }

    [Fact]
    public void QualifyingWithANonexistentModuleRaisesThePartTwoExistenceError() =>
        Assert.Equal(
            "existence_error(module,missing)",
            PrologTestHost.RunGoal("catch(missing:true, error(E, _), write_canonical(E))")
        );

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoDatabaseUpdatesInDefaultUserBodyRejectImportsAcrossConsults(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(store). :- export(p/1). :- end_module(store).
            :- body(store). :- dynamic(p/1). p(original). :- end_body(store).
            :- body(user). :- import(store). :- end_body(user).
            """ + "\n",
            "default-user.pl"
        );
        engine.ConsultOrThrow("later :- asserta(p(later)).\n", "later.pl");
        Assert.True(engine.Query("catch((later, fail), error(permission_error(modify,implicit,p/1), _), true)").Prove());
        foreach (var operation in new[] { "asserta(p(a))", "assertz(p(b))", "retract(p(_))", "retractall(p(_))", "abolish(p/1)" })
        {
            Assert.True(
                engine.Query($"catch(({operation}, fail), error(permission_error(modify,implicit,p/1), _), true)").Prove(),
                operation
            );
        }
        Assert.True(engine.Query("findall(X, store:p(X), [original])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoDatabaseUpdatesLeaveTheNameFreeAfterCompilationFails(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(provider). :- export(p/1). :- end_module(provider).
            :- module(client). :- end_module(client).
            :- body(provider). p(original). :- end_body(provider).
            :- body(client). :- end_body(client).
            nest(0, true) :- !.
            nest(N, (true -> Body)) :- M is N - 1, nest(M, Body).
            """ + "\n",
            "before.pl"
        );
        foreach (var assertion in new[] { "asserta", "assertz" })
        {
            var goal =
                $"nest({TermReader.MaxNestingDepth + 1}, Body), "
                + $"catch(({assertion}(client:(p(rejected) :- Body)), fail), error(resource_error(stack), _), true)";
            Assert.True(engine.Query(goal).Prove());
            Assert.False(engine.Query("current_predicate(client:p/1)").Prove());
        }

        engine.ConsultOrThrow(":- body(client). :- import(provider). :- end_body(client).\n", "after.pl");
        Assert.True(engine.Query("findall(X,client:p(X),[original])").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void IsoDatabaseUpdatesCanImportAfterAbolishingALocalProcedure(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(store). :- export(p/1). :- end_module(store).
            :- module(client). :- end_module(client).
            :- body(store). :- dynamic(p/1). p(original). :- end_body(store).
            :- body(client). :- dynamic(p/1). p(local). :- end_body(client).
            """ + "\n",
            "local.pl"
        );
        Assert.True(engine.Query("abolish(client:p/1)").Prove());
        engine.ConsultOrThrow(":- body(client). :- import(store). :- end_body(client).\n", "import.pl");
        Assert.True(engine.Query("predicate_property(client:p(_), imported_from(store))").Prove());
        Assert.True(
            engine.Query("catch((client:retract(p(_)), fail), error(permission_error(modify,implicit,p/1), _), true)").Prove()
        );
        Assert.True(engine.Query("findall(X, client:p(X), [original])").Prove());
    }

    [Fact]
    public void IsoDatabaseUpdatesKeepModernUseModuleAliasesSeparateFromIsoImports()
    {
        Write(
            "legacy.pl",
            ":- module(legacy,[thing/1,other/1]). :- dynamic thing/1. :- dynamic other/1. thing(original). other(a).\n"
        );
        var path = Write(
            "main.pl",
            """
            :- body(user).
            :- use_module(legacy).
            :- end_body(user).
            :- body(user).
            :- import(legacy, thing/1).
            :- initialization((
                catch((abolish(thing/1), fail), error(permission_error(modify,implicit,thing/1), _), true),
                abolish(other/1),
                legacy:thing(original), \+ current_predicate(legacy:other/1), write(ok)
            )).
            :- end_body(user).
            """ + "\n"
        );
        Assert.Equal("ok", RunFile(path));
    }

    [Fact]
    public void IsoDatabaseUpdatesWithModernAssertRespectCallerAndExplicitOwner()
    {
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(
            """
            :- module(store). :- export(p/1). :- end_module(store).
            :- module(client). :- export(test/0). :- end_module(client).
            :- body(store). :- dynamic(p/1). p(original). :- end_body(store).
            :- body(client).
            :- import(store).
            test :-
                catch((assert(p(hidden)), fail), error(permission_error(modify,implicit,p/1), _), true),
                G = assert(p(hidden)),
                catch((call(G), fail), error(permission_error(modify,implicit,p/1), _), true),
                assert(store:p(explicit)), findall(X,p(X),[original,explicit]).
            :- end_body(client).
            """ + "\n",
            "modern-assert.pl"
        );
        Assert.True(engine.Query("client:test").Prove());
    }

    [Fact]
    public void IsoDatabaseOperationsUseTheirCallingModuleAndRejectImplicitImports()
    {
        const string source = """
            :- module(store).
            :- export(item/1).
            :- export(put/1).
            :- export(all/1).
            :- end_module(store).

            :- module(client).
            :- export(run/0).
            :- end_module(client).

            :- body(store).
            :- dynamic(item/1).
            put(X) :- assertz(item(X)).
            all(L) :- findall(X, item(X), L).
            :- end_body(store).

            :- body(client).
            :- import(store).
            run :-
                put(one),
                store:assertz(item(two)),
                all(L), write(L), nl,
                catch(assertz(item(three)), error(permission_error(modify, implicit, PI), _), write(PI)), nl,
                catch(clause(item(_), _), error(permission_error(access, implicit, PI2), _), write(PI2)).
            :- initialization(run).
            :- end_body(client).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "iso-database.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("[one,two]\nitem/1\nitem/1", output.ToString());
    }

    [Fact]
    public void ClauseInspectsStaticProceduresInTheirDefiningModule()
    {
        const string source = """
            :- module(facts).
            :- export(item/1).
            :- end_module(facts).

            :- module(client).
            :- export(run/0).
            :- end_module(client).

            :- body(facts).
            item(one).
            item(X) :- X = two.
            hidden(secret).
            :- end_body(facts).

            :- body(client).
            :- import(facts, item/1).
            run :-
                findall(X, (clause(facts:item(X), B), call(B)), Clauses), write(Clauses), nl,
                facts:clause(hidden(X), B2), write(X-B2), nl,
                catch(clause(item(_), _), error(permission_error(access, implicit, PI), _), write(PI)).
            :- initialization(run).
            :- end_body(client).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "iso-static-clause.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("[one,two]\nsecret-true\nitem/1", output.ToString());
    }

    [Fact]
    public void ModernDynamicModuleClausesRemainInspectableAndRetractable()
    {
        using var engine = new PrologEngine();
        var loaded = engine.ConsultText(
            """
            :- module(memo, [item/1]).
            :- dynamic item/1.
            local(one).
            item(X) :- local(X).
            """ + "\n",
            "modern-stored-clause.pl"
        );

        Assert.Empty(loaded.Diagnostics);
        Assert.True(engine.Query("clause(memo:item(Y), B), call(B), Y == one").Prove());
        Assert.True(engine.Query("retract((memo:item(X) :- _))").Prove());
        Assert.False(engine.Query("memo:item(_)").Prove());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void LaterModuleBodyKeepsOriginalDynamicRulesInOrder(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(
            """
            :- module(store). :- end_module(store).
            :- body(store).
            :- dynamic(item/1).
            item(a). item(b).
            local(c).
            :- end_body(store).
            :- body(store).
            item(X) :- local(X).
            item(d). item(e).
            :- end_body(store).

            """,
            "bodies.pl"
        );

        Assert.True(engine.Query("findall(X, store:item(X), [a,b,c,d,e])").Prove());
        Assert.True(engine.Query("retract((store:item(X) :- local(X)))").Prove());
        Assert.True(engine.Query("findall(X, store:item(X), [a,b,d,e])").Prove());
    }

    [Fact]
    public void DynamicModuleClausesRetainTheirUnqualifiedSourceBodies()
    {
        const string source = """
            :- module(store).
            :- export(item/1).
            :- end_module(store).

            :- body(store).
            :- dynamic(item/1).
            local(one).
            item(X) :- local(X).
            :- initialization((
                clause(item(X), B), B = local(X), call(B), write(X), nl,
                retract((item(Y) :- local(Y))),
                ( item(_) -> write(present) ; write(removed) )
            )).
            :- end_body(store).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "iso-dynamic-clause.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("one\nremoved", output.ToString());
    }

    [Fact]
    public void IsoMetapredicateArgumentsUseStaticAndExplicitCallingContexts()
    {
        const string source = """
            :- module(runner).
            :- export(run/1).
            :- metapredicate(run(:)).
            :- end_module(runner).

            :- module(client).
            :- export(go/0).
            :- end_module(client).

            :- body(runner).
            run(Goal) :- call(Goal).
            local :- write(runner).
            :- end_body(runner).

            :- body(client).
            :- import(runner, run/1).
            local :- write(client).
            go :-
                run(local),
                runner:run(local),
                predicate_property(run(_), metapredicate(Template)),
                write(Template).
            :- initialization(go).
            :- end_body(client).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "iso-meta.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("clientrunnerrun(:)", output.ToString());
    }

    [Fact]
    public void ExplicitQualificationSetsTheContextOfBuiltInMetaPredicatesAndControls()
    {
        const string source = """
            :- module(first).
            :- export(run/0).
            :- end_module(first).

            :- module(second).
            :- export(local/1).
            :- end_module(second).

            :- body(first).
            local(first).
            run :-
                second:findall(X, local(X), L), write(L),
                second:(local(Y), once(local(Y))), write(Y),
                second:(\+ local(missing)).
            :- initialization(run).
            :- end_body(first).

            :- body(second).
            local(second).
            :- end_body(second).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "iso-explicit-context.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("[second]second", output.ToString());
    }

    [Fact]
    public void AnUnknownProcedureInAnIsoBodyCarriesItsModuleInTheError()
    {
        const string source = """
            :- module(contextual).
            :- export(run/0).
            :- end_module(contextual).

            :- body(contextual).
            run :- catch(missing, error(existence_error(procedure, contextual:missing/0), _), write(ok)).
            :- initialization(run).
            :- end_body(contextual).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "iso-unknown.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("ok", output.ToString());
    }

    [Theory]
    [InlineData(":- module(compatibility, []).")]
    [InlineData(":- use_module(compatibility).")]
    [InlineData(":- meta_predicate(run(0)).")]
    public void StrictIsoRejectsCompatibilityModuleDirectives(string source)
    {
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = TextWriter.Null };

        var loaded = engine.ConsultText(source + "\n", "compatibility.pl");

        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.StrictIsoViolation);
    }

    [Fact]
    public void IsoReexportsPreserveTheImportingAndDefiningModules()
    {
        const string source = """
            :- module(base).
            :- export(value/1).
            :- end_module(base).

            :- module(facade).
            :- reexport(base).
            :- end_module(facade).

            :- module(client).
            :- export(run/0).
            :- end_module(client).

            :- body(base).
            value(ok).
            :- end_body(base).

            :- body(facade).
            :- end_body(facade).

            :- body(client).
            :- import(facade).
            run :-
                value(X), write(X),
                predicate_property(value(_), imported_from(facade)),
                predicate_property(value(_), defined_in(base)),
                current_predicate(facade:value/1),
                write(done).
            :- initialization(run).
            :- end_body(client).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "iso-reexport.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("okdone", output.ToString());
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void SelectiveReexportCyclesPropagateOnlyAvailableNames(PrologLanguageMode mode)
    {
        const string source = """
            :- module(a). :- export(a/0). :- reexport(b, [b/0, c/0]). :- end_module(a).
            :- module(b). :- export(b/0). :- reexport(c, c/0). :- end_module(b).
            :- module(c). :- export(c/0). :- reexport(a, a/0). :- end_module(c).
            :- body(a). a. :- end_body(a).
            :- body(b). b. :- end_body(b).
            :- body(c). c. :- end_body(c).
            """;
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(source + "\n", "cycle.pl");
        Assert.True(engine.Query("a:c, c:a, a:b").Prove());
        var modules = new ModuleTable(engine.Program.Modules);
        Assert.Equal("c", modules.DefiningModuleOf("a", new PredicateIndicator("c", 0)));
        Assert.False(modules.Exports("b", new PredicateIndicator("a", 0)));
    }

    [Theory]
    [InlineData(":- module(provider). :- end_module(provider).")]
    [InlineData("")]
    public void RejectedReexportDoesNotPublishAnAbsentPredicate(string provider)
    {
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
        var loaded = engine.ConsultText(
            provider + " :- module(bridge). :- reexport(provider, missing/0). :- end_module(bridge).\n",
            "missing.pl"
        );
        var error = Assert.Single(loaded.Diagnostics);
        Assert.Equal(CompilerDiagnosticIds.InvalidIsoModuleText, error.Id);
        Assert.False(new ModuleTable(engine.Program.Modules).Exports("bridge", new PredicateIndicator("missing", 0)));
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void SharedReexportsResolveBeforeBodiesAndKeepDistinctDefinitionsInConflict(PrologLanguageMode mode)
    {
        const string interfaces = """
            :- module(left). :- reexport(origin). :- end_module(left).
            :- module(right). :- reexport(origin, p/1). :- end_module(right).
            :- module(origin). :- export(p/1). :- end_module(origin).
            :- module(other). :- export(p/1). :- end_module(other).
            :- module(client). :- end_module(client).
            """;
        using var engine = new PrologEngine(mode);
        engine.ConsultOrThrow(interfaces + "\n", "interfaces.pl");
        engine.ConsultOrThrow(":- body(client). :- import([right, left]). :- end_body(client).\n", "client.pl");
        engine.ConsultOrThrow(":- body(origin). p(a). p(b). :- end_body(origin).\n", "origin.pl");
        Assert.True(engine.Query("findall(X, client:p(X), [a,b])").Prove());
        Assert.True(engine.Query("findall(M, predicate_property(client:p(_), imported_from(M)), [right,left])").Prove());
        var result = engine.ConsultText(":- body(client). :- import(other, p/1). :- end_body(client).\n", "other.pl");
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(CompilerDiagnosticIds.InvalidIsoModuleText, error.Id);
        Assert.Contains("from right", error.Message, StringComparison.Ordinal);
        Assert.True(engine.Query("predicate_property(client:p(_), defined_in(origin))").Prove());
    }

    [Fact]
    public void ConflictingForwardReexportsKeepTheEarlierLongerRoute()
    {
        const string text = """
            :- module(joined). :- reexport(bridge). :- reexport(other, p/0). :- end_module(joined).
            :- module(bridge). :- reexport(origin). :- end_module(bridge).
            :- module(other). :- export(p/0). :- end_module(other).
            :- module(origin). :- export(p/0). :- end_module(origin).
            """;
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
        var result = engine.ConsultText(text + "\n", "conflict.pl");
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(CompilerDiagnosticIds.InvalidIsoModuleText, error.Id);
        Assert.Contains("from bridge", error.Message, StringComparison.Ordinal);
        Assert.Equal(text.IndexOf("p/0", StringComparison.Ordinal), error.Span.Start);
        var modules = new ModuleTable(engine.Program.Modules);
        Assert.Equal("origin", modules.DefiningModuleOf("joined", new PredicateIndicator("p", 0)));
    }

    [Fact]
    public void ReexportCycleWithAnExitKeepsAPathToTheDefinition()
    {
        const string text = """
            :- module(a). :- reexport([b, origin]). :- end_module(a).
            :- module(b). :- reexport(a). :- end_module(b).
            :- module(origin). :- export(p/0). :- end_module(origin).
            :- body(origin). p. :- end_body(origin).
            """;
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
        engine.ConsultOrThrow(text + "\n", "cycle.pl");
        Assert.True(engine.Query("a:p, b:p, predicate_property(b:p, defined_in(origin))").Prove());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidationKeepsModuleReadersIndependent(bool configured)
    {
        var modules = new ModuleTable();
        var live = modules.Catalog.Declare("words");
        if (configured)
        {
            live.Operators.Define(500, OperatorType.Xfx, "joins");
            live.CharacterConversions.Set('x', 'y');
            live.Flags.SetDoubleQuotes(DoubleQuotesMode.Atom);
            live.RecordPreparedBody();
        }

        var validation = modules.CopyForPreparation(new ModuleCatalog());
        Assert.True(validation.Catalog.TryGet("words", out var copy));
        Assert.NotNull(copy);
        Assert.False(copy.TryTakePreparedBody(out _));
        Assert.Equal(configured, copy.Operators.IsOperator("joins"));
        Assert.Equal(configured ? 'y' : 'x', copy.CharacterConversions.Convert('x'));
        Assert.Equal(configured ? DoubleQuotesMode.Atom : DoubleQuotesMode.Codes, copy.Flags.DoubleQuotes);

        copy.Operators.Define(600, OperatorType.Xfx, "local");
        copy.CharacterConversions.Set('x', 'z');
        copy.Flags.SetDoubleQuotes(DoubleQuotesMode.Chars);
        Assert.False(live.Operators.IsOperator("local"));
        Assert.Equal(configured ? 'y' : 'x', live.CharacterConversions.Convert('x'));
        Assert.Equal(configured ? DoubleQuotesMode.Atom : DoubleQuotesMode.Codes, live.Flags.DoubleQuotes);
        Assert.Equal(configured, live.TryTakePreparedBody(out _));
    }

    [Fact]
    public void ValidationKeepsDistinctPredicatesWhenAdjacentDeclarationsMatch()
    {
        var modules = new ModuleTable();
        var live = modules.Catalog.Declare("words");
        ModulePredicateIndicator[] names = [new("first", 1), new("next", 2), new("last", 1), new("last", 2)];
        foreach (var name in names)
        {
            var predicate = live.Predicate(name);
            predicate.Exported = true;
            predicate.Defined = true;
            predicate.Multifile = true;
        }

        var validation = modules.CopyForPreparation(new ModuleCatalog());
        var copy = validation.Catalog.Declare("words");
        live.Predicate(names[1]).Exported = false;
        Assert.True(copy.TryPredicate(names[1], out var second));
        Assert.NotNull(second);
        Assert.True(second.Exported);
        Assert.Equal(names[1], second.Indicator);
        second.Defined = false;
        copy.Predicate(names[0]).Dynamic = true;

        var all = copy.Predicates.ToArray();
        Assert.Equal(names, all.Select(predicate => predicate.Indicator));
        Assert.Same(second, all[1]);
        Assert.Same(all[0], copy.Predicate(names[0]));
        Assert.All(all, predicate => Assert.Equal("words", predicate.DefiningModule));
        Assert.True(all[0].Dynamic);
        Assert.False(all[1].Dynamic);
        Assert.False(all[1].Defined);
        Assert.True(all[2].Defined);
        all[2].Multifile = false;
        Assert.True(all[3].Multifile);
        Assert.True(live.Predicate(names[2]).Multifile);
        Assert.True(live.Predicate(names[1]).Defined);
        Assert.False(live.Predicate(names[0]).Dynamic);
    }

    [Fact]
    public void ValidationPreservesImportIdentityAndLocalOverrides()
    {
        var modules = new ModuleTable();
        var goal = new PredicateIndicator("goal", 1);
        var other = new PredicateIndicator("other", 1);
        modules.Declare("source", [goal, other]);
        modules.Declare("unrelated", [goal, other]);
        Assert.True(modules.TryImport("bridge", goal, "source", out _));

        var validation = modules.CopyForPreparation(new ModuleCatalog());
        Assert.Equal([goal, other], validation.ExportsOf("source"));
        Assert.True(validation.TryImport("client", goal, "source", out _));
        Assert.True(validation.TryImport("client", goal, "bridge", out _));
        Assert.False(validation.TryImport("client", goal, "unrelated", out var conflict));
        Assert.Equal("source", conflict);

        validation.Define("source", goal);
        validation.DeclareMeta("source", "goal", 1, [(0, 0)], ":");
        Assert.True(validation.Defines("source", goal));
        Assert.False(validation.Defines("source", other));
        Assert.Equal([0], Assert.IsType<int[]>(validation.MetaArgumentsOf("client", goal)));
        Assert.Null(validation.MetaArgumentsOf("source", other));
        Assert.False(modules.Defines("source", goal));
        Assert.Null(modules.MetaArgumentsOf("source", goal));
    }

    [Fact]
    public void ValidationResolvesImportedMetaArgumentsWithoutChangingPredefinedModes()
    {
        var modules = new ModuleTable();
        var indicator = new PredicateIndicator("apply", 3);
        modules.Define("provider", indicator);
        modules.DeclareMeta("provider", "apply", 3, [(2, 0), (0, 2)], "2?:");
        Assert.True(modules.TryImport("consumer", indicator, "provider", out _));

        var validation = modules.CopyForPreparation(new ModuleCatalog());
        Assert.Equal(
            [2, ModuleTable.OrdinaryArgument, 0],
            Assert.IsType<int[]>(validation.MetaArgumentsOf("consumer", indicator))
        );
        var builtin = new PredicateIndicator("catch", 3);
        var modes = Assert.IsType<int[]>(validation.MetaArgumentsOf(builtin));
        Assert.Equal([0, ModuleTable.OrdinaryArgument, 0], modes);
        modes[0] = 3;
        Assert.Equal([0, ModuleTable.OrdinaryArgument, 0], Assert.IsType<int[]>(modules.MetaArgumentsOf(builtin)));
    }

    [Fact]
    public void MissingImportsPreserveMetaDefaultsAndObserveLaterImports()
    {
        var modules = new ModuleTable();
        var indicator = new PredicateIndicator("apply", 1);
        modules.DeclareMeta("apply", 1, [(0, 0)]);

        Assert.Null(modules.DefiningModuleOf("consumer", indicator));
        Assert.Equal([0], Assert.IsType<int[]>(modules.MetaArgumentsOf("consumer", indicator)));
        Assert.Null(modules.MetaArgumentsOf("consumer", new PredicateIndicator("missing", 1)));

        modules.Define("provider", indicator);
        modules.DeclareMeta("provider", "apply", 1, [(0, 1)], ":");
        Assert.True(modules.TryImport("consumer", indicator, "provider", out _));

        Assert.Equal("provider", modules.DefiningModuleOf("consumer", indicator));
        Assert.Equal([1], Assert.IsType<int[]>(modules.MetaArgumentsOf("consumer", indicator)));
    }

    [Fact]
    public void CompilerResolutionUsesModuleMetadataInstalledByGeneratedCode()
    {
        var catalog = new ModuleCatalog();
        var runtimeIndicator = new ModulePredicateIndicator("apply", 1);
        var generated = catalog.Declare("generated").Predicate(runtimeIndicator);
        generated.Exported = true;
        generated.Defined = true;
        generated.MetapredicateTemplate = ":";
        Assert.True(catalog.Declare("runtime").TryImport(runtimeIndicator, "generated", out _));

        var modules = new ModuleTable(catalog);
        var compilerIndicator = new PredicateIndicator("apply", 1);

        Assert.False(modules.TryImport("runtime", compilerIndicator, "other", out var conflict));
        Assert.True(modules.TryImport("runtime", compilerIndicator, "generated", out _));
        Assert.Equal("generated", conflict);
        Assert.True(modules.Exports("generated", compilerIndicator));
        Assert.Contains(compilerIndicator, modules.ExportsOf("generated"));
        Assert.Equal("generated", modules.ImportedFrom("runtime", compilerIndicator));
        Assert.Equal([0], Assert.IsType<int[]>(modules.MetaArgumentsOf("runtime", compilerIndicator)));
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void RuntimeQualifiedGoalsFollowImportsAndReexportsDespiteCollisions(PrologLanguageMode mode)
    {
        const string source = """
            :- module(other).
            :- export(q/1).
            :- end_module(other).
            :- body(other).
            q(wrong).
            :- end_body(other).

            :- module(base).
            :- export(q/1).
            :- end_module(base).
            :- body(base).
            q(right).
            :- end_body(base).

            :- module(facade).
            :- reexport(base).
            :- end_module(facade).
            :- body(facade).
            :- end_body(facade).

            :- module(c).
            :- export(run/0).
            :- end_module(c).
            :- body(c).
            :- import(facade).
            run :- Goal = q(X), call(Goal), write(X), c:q(Y), write(Y).
            :- end_body(c).

            q(user).
            :- initialization(c:run).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "runtime-import-lookup.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("rightright", output.ToString());
    }

    [Fact]
    public void RuntimeQualificationDoesNotFallBackToAnInvisibleUserProcedure()
    {
        const string source = """
            :- module(k).
            :- end_module(k).
            :- body(k).
            :- end_body(k).

            a1(user).
            :- initialization(catch(k:a1, error(existence_error(procedure, k:a1/0), _), write(ok))).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "invisible-user-procedure.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("ok", output.ToString());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void QualifiedBuiltInMetaPredicatesRetainTheirCallingContextDespiteCollisions(PrologLanguageMode mode)
    {
        const string source = """
            :- module(c).
            :- export(local/1).
            :- end_module(c).
            :- body(c).
            local(c).
            :- end_body(c).

            :- module(caller).
            :- export(run/0).
            :- end_module(caller).
            :- body(caller).
            run :-
                c:call(local(A)), write(A),
                c:once(local(B)), write(B),
                c:findall(X, local(X), L), write(L),
                c:bagof(Y, local(Y), Bag), write(Bag),
                c:setof(Z, local(Z), Set), write(Set),
                c:catch(local(D), _, fail), write(D),
                c:catch(throw(ball), ball, local(E)), write(E).
            :- end_body(caller).

            local(user).
            :- initialization(caller:run).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "qualified-meta-context.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("cc[c][c][c]cc", output.ToString());
    }

    [Fact]
    public void QualifiedModernMetaPredicatesCoverFreezeAndExtendedHigherOrderArities()
    {
        const string source = """
            :- module(modern_meta).
            :- export(run/0).
            :- end_module(modern_meta).
            :- body(modern_meta).
            run :-
                modern_meta:freeze(X, local(freeze)), X = 1,
                modern_meta:maplist(local5, [a], [b], [c], [d], [e]),
                modern_meta:maplist(local6, [a], [b], [c], [d], [e], [f]),
                modern_meta:maplist(local7, [a], [b], [c], [d], [e], [f], [g]),
                list_to_assoc([a-one], Assoc), modern_meta:map_assoc(local, Assoc),
                modern_meta:call_nth(local(count), Nth),
                modern_meta:countall(local(count), Count),
                modern_meta:initialization(local(initialization), after_load),
                write(Nth-Count).
            local(Value) :- write(Value).
            local5(_, _, _, _, _) :- write(maplist5).
            local6(_, _, _, _, _, _) :- write(maplist6).
            local7(_, _, _, _, _, _, _) :- write(maplist7).
            :- end_body(modern_meta).

            local(user).
            :- initialization(modern_meta:run).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "modern-meta-positions.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("freezemaplist5maplist6maplist7onecountcountinitialization1-1", output.ToString());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void RuntimeBuiltDatabaseGoalsRejectQualifiedImportedProcedures(PrologLanguageMode mode)
    {
        const string source = """
            :- module(provider).
            :- export(e/1).
            :- export(f/0).
            :- end_module(provider).
            :- body(provider).
            :- dynamic(e/1).
            :- dynamic(f/0).
            e(orig).
            f.
            :- end_body(provider).

            :- module(imp).
            :- end_module(imp).
            :- body(imp).
            :- import(provider).
            :- end_body(imp).

            :- initialization((
                A = asserta(imp:e(zed)),
                catch(call(A), error(permission_error(modify, implicit, e/1), _), write(assert)),
                B = abolish(imp:f/0),
                catch(call(B), error(permission_error(modify, implicit, f/0), _), write(abolish)),
                C = retract(imp:e(orig)),
                catch(call(C), error(permission_error(modify, implicit, e/1), _), write(retract)),
                D = clause(imp:e(_), _),
                catch(call(D), error(permission_error(access, implicit, e/1), _), write(clause)),
                findall(X, imp:e(X), Items), write(Items)
            )).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "qualified-import-modification.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("assertabolishretractclause[orig]", output.ToString());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void RuntimeBuiltAssertionNormalizesAQualifiedRuleInsideAnotherQualification(PrologLanguageMode mode)
    {
        const string source = """
            :- module(m).
            :- end_module(m).
            :- body(m).
            :- end_body(m).

            :- module(dm).
            :- export(h/0).
            :- end_module(dm).
            :- body(dm).
            :- dynamic(h/0).
            :- end_body(dm).

            :- initialization((
                B = true,
                Rule =.. [':-', dm:h, B],
                Goal = asserta(m:Rule),
                call(Goal),
                dm:h,
                write(ok)
            )).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "nested-qualified-rule.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("ok", output.ToString());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void RuntimeBuiltClauseEnumeratesQualifiedStaticClauses(PrologLanguageMode mode)
    {
        const string source = """
            :- module(fixed).
            :- export(p/1).
            :- end_module(fixed).
            :- body(fixed).
            p(one).
            p(two).
            :- end_body(fixed).

            :- initialization((
                Goal = clause(fixed:p(X), B),
                findall(X-B, call(Goal), Clauses),
                write(Clauses)
            )).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "qualified-static-clause.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("[one-true,two-true]", output.ToString());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso, "asserta(fixed:p(two))")]
    [InlineData(PrologLanguageMode.StrictIso, "retract(fixed:p(one))")]
    [InlineData(PrologLanguageMode.StrictIso, "retractall(fixed:p(_))")]
    [InlineData(PrologLanguageMode.StrictIso, "abolish(fixed:p/1)")]
    [InlineData(PrologLanguageMode.Modern, "asserta(fixed:p(two))")]
    [InlineData(PrologLanguageMode.Modern, "retract(fixed:p(one))")]
    [InlineData(PrologLanguageMode.Modern, "retractall(fixed:p(_))")]
    [InlineData(PrologLanguageMode.Modern, "abolish(fixed:p/1)")]
    public void RuntimeBuiltDatabaseGoalsRejectQualifiedStaticProcedures(PrologLanguageMode mode, string operation)
    {
        var source = $"""
            :- module(fixed).
            :- export(p/1).
            :- end_module(fixed).
            :- body(fixed).
            p(one).
            :- end_body(fixed).

            :- initialization((
                Goal = {operation},
                catch(call(Goal), error(permission_error(modify, static_procedure, _), _), write(ok)),
                fixed:p(one)
            )).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "qualified-static-modification.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("ok", output.ToString());
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ModuleProcedureKeysDoNotShareUserAtomNames(PrologLanguageMode mode)
    {
        const string source = """
            :- module(m).
            :- export(h/1).
            :- end_module(m).
            :- body(m).
            h(module).
            :- end_body(m).

            'm:h'(user).
            'foo:bar'(plain).
            :- initialization((
                findall(X, m:h(X), ModuleResults),
                findall(X, 'm:h'(X), UserResults),
                write(ModuleResults), write(UserResults),
                predicate_property('foo:bar'(_), defined_in(user)),
                assertz('asserted:atom'(dynamic)),
                predicate_property('asserted:atom'(_), defined_in(user)),
                current_predicate('m:h'/1),
                catch('no:such'(1), error(existence_error(procedure, 'no:such'/1), _), write(undefined)),
                write(ok)
            )).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output, Input = TextReader.Null };

        var loaded = engine.ConsultText(source + "\n", "module-key-name-space.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("[module][user]undefinedok", output.ToString());
    }

    [Fact]
    public void ModuleProcedureKeysRemainDistinctForArbitraryAtomText()
    {
        const string marker = "\u001f";
        var ordinary = ModuleProcedureName.For("user", marker + "m\\" + marker + ":p");
        var qualified = ModuleProcedureName.For(marker + "m\\" + marker, ":p");

        Assert.NotEqual(ordinary, qualified);
        Assert.True(ModuleProcedureName.TryDecode(ordinary, out var ordinaryModule, out var ordinaryName));
        Assert.Equal("user", ordinaryModule);
        Assert.Equal(marker + "m\\" + marker + ":p", ordinaryName);
        Assert.True(ModuleProcedureName.TryDecode(qualified, out var qualifiedModule, out var qualifiedName));
        Assert.Equal(marker + "m\\" + marker, qualifiedModule);
        Assert.Equal(":p", qualifiedName);
    }

    [Fact]
    public void ModuleDatabaseErrorsUseSourceCulprits()
    {
        const string source = """
            :- module(m).
            :- end_module(m).
            :- body(m).
            fixed.
            :- initialization((
                catch(clause(_, true), error(instantiation_error, _), write(clause)),
                catch(asserta((_ :- true)), error(instantiation_error, _), write(assert)),
                catch(retract(_), error(instantiation_error, _), write(retract)),
                catch(asserta(fixed), error(permission_error(modify, static_procedure, fixed/0), _), write(permission))
            )).
            :- end_body(m).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };
        var loaded = engine.ConsultText(source + "\n", "module-source-errors.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("clauseassertretractpermission", output.ToString());
    }

    [Fact]
    public void QualifiedMetaCallErrorsNameTheWholeSourceGoalWithoutSideEffects()
    {
        const string source = """
            :- module(m).
            :- end_module(m).

            :- initialization((
                catch(call(m:3), error(E1, _), true),
                E1 == type_error(callable, m:3),
                catch(call(m:(write(side_effect), 3)), error(E2, _), true),
                E2 == type_error(callable, m:(write(side_effect), 3)),
                catch(call((write(local_effect), 3)), error(E3, _), true),
                E3 == type_error(callable, (write(local_effect), 3)),
                write(ok)
            )).
            """;

        var output = new StringWriter();
        using var engine = new PrologEngine(PrologLanguageMode.StrictIso) { Output = output, Input = TextReader.Null };
        var loaded = engine.ConsultText(source + "\n", "qualified-call-errors.pl");

        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal("ok", output.ToString());
    }

    [Fact]
    public void ExportRejectsImportedAndUndefinedProcedures()
    {
        const string source = """
            :- module(provider).
            :- export(p/0).
            :- end_module(provider).
            :- body(provider).
            p.
            :- end_body(provider).

            :- module(imported_export).
            :- export(p/0).
            :- end_module(imported_export).
            :- body(imported_export).
            :- import(provider, p/0).
            :- end_body(imported_export).

            :- module(undefined_export).
            :- export(missing/0).
            :- end_module(undefined_export).
            :- body(undefined_export).
            :- end_body(undefined_export).
            """;

        using var engine = new PrologEngine(PrologLanguageMode.StrictIso);
        var loaded = engine.ConsultText(source + "\n", "invalid-exports.pl");

        Assert.False(loaded.Success);
        Assert.Equal(2, loaded.Diagnostics.Count(diagnostic => diagnostic.Id == "DPL1019"));
        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Message.Contains("imported", StringComparison.Ordinal));
        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Message.Contains("missing/0", StringComparison.Ordinal));
    }
}
