using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// The library predicates every engine gets: text conversions, the list library, sorting, and
/// aggregation.
/// </summary>
public sealed class StandardLibraryTests
{
    [Fact]
    public void BundledRulesKeepQuotedCodesAndExplicitRuleFormsWhenStorageGrows()
    {
        const string source = """
            item("a").
            item(X) :- X = "b".
            (item(X) :- X = "c").
            ':-'(item(X), X = "d").
            more("😀") :- item("a").
            """;
        var library = new ProgramLoader.BundledLibrary(source, "library", clauseCapacity: 1, predicateCapacity: 1);
        Assert.True(library.HasOnlyStaticClauses);
        using var engine = new PrologEngine();
        library.Load(engine.Program, engine.Machine, new ModuleTable(engine.Program.Modules));
        Assert.True(engine.Query("findall(X, item(X), [[97],[98],[99],[100]]), more([128512])").Prove());
    }

    [Fact]
    public void BundledReaderRetriesFromTheStartForOperatorDirectives()
    {
        const string source = "item(first). :- op(600, xfx, joins). item(a joins b).";
        var library = new ProgramLoader.BundledLibrary(source, "library");
        Assert.False(library.HasOnlyStaticClauses);
        using var engine = new PrologEngine();
        library.Load(engine.Program, engine.Machine, new ModuleTable(engine.Program.Modules));
        Assert.True(engine.Query("findall(X, item(X), [first,joins(a,b)])").Prove());
    }

    [Fact]
    public void BundledReaderReportsAllOrdinaryParseDiagnostics()
    {
        const string source = "fine. broken(X Y). recovered. another(X Y).";
        var parsed = TermReader.ReadProgram(source, "sample");
        Assert.Equal(2, parsed.Diagnostics.Count);
        var error = Assert.Throws<PrologException>(() => new ProgramLoader.BundledLibrary(source, "sample"));
        Assert.Equal($"The sample library failed to parse: {string.Join("; ", parsed.Diagnostics)}", error.Message);
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void PatchingBundledCodeAndChangingMetadataStayLocalToTheEngine(PrologLanguageMode mode)
    {
        using var original = new PrologEngine(mode);
        using var changed = new PrologEngine(mode);
        var program = changed.Program;
        var findAll = program.Symbols.InternFunctor("findall", 3);
        program.Patch(program.EntryPointOf(findAll), (int)OpCode.Fail);
        var indicator = new ModulePredicateIndicator("findall", 3);
        program.Modules.Declare("user").Predicate(indicator).Exported = true;

        using var later = new PrologEngine(mode);
        const string goal = "findall(X, (X = a ; X = b ; X = a), [a,b,a])";
        Assert.False(changed.Query(goal).Prove());
        foreach (var engine in new[] { original, later })
        {
            Assert.False(engine.Program.Modules.Declare("user").Predicate(indicator).Exported);
            Assert.True(engine.Query(goal).Prove());
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.Modern)]
    [InlineData(PrologLanguageMode.StrictIso)]
    public void BundledLibrariesPreserveSourceRegistrationOrder(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var program = new BytecodeProgram(mode, new() { DoubleQuotes = DoubleQuotesMode.Codes });
        var modules = new ModuleTable(program.Modules);
        CoreBuiltins.RegisterAll(program);
        using var machine = new Machine(program);

        Load(BootstrapLibrary.Source, "bootstrap");
        Load(StandardLibrary.Source, "library");

        var actual = engine.Program;
        Assert.Equal(
            program.Modules.Declare("user").Predicates.Select(p => p.Indicator),
            actual.Modules.Declare("user").Predicates.Select(p => p.Indicator)
        );
        Assert.Equal(program.Symbols.AtomCount, actual.Symbols.AtomCount);
        for (var id = 0; id < program.Symbols.AtomCount; id++)
            Assert.Equal(program.Symbols.AtomName(id), actual.Symbols.AtomName(id));
        Assert.Equal(program.Symbols.FunctorCount, actual.Symbols.FunctorCount);
        for (var id = 0; id < program.Symbols.FunctorCount; id++)
            Assert.Equal(program.Symbols.GetFunctor(id), actual.Symbols.GetFunctor(id));

        void Load(string source, string name)
        {
            var parsed = TermReader.ReadProgram(source, name);
            Assert.True(parsed.Success);
            var loader = new ProgramLoader(program, machine, modules, userPredicates: false);
            Assert.True(loader.Load(parsed.Clauses, name).Success);
        }
    }

    [Theory]
    [InlineData(":- dynamic(item/1). item(original).", "retract(item(original)), \\+ item(_)")]
    [InlineData("item --> [token].", "item([token], [])")]
    public void LibraryDirectivesAndGrammarRulesUseTheOrdinaryLoader(string source, string goal)
    {
        var library = new ProgramLoader.BundledLibrary($"prefix. {source}\n", "example");
        foreach (var mode in new[] { PrologLanguageMode.Modern, PrologLanguageMode.StrictIso })
        {
            using var engine = new PrologEngine(mode);
            library.Load(engine.Program, engine.Machine, new ModuleTable(engine.Program.Modules));
            Assert.True(engine.Query($"prefix, {goal}").Prove());
        }
    }

    [Theory]
    [InlineData("item(a). item(b). item(a). item(one, two).")]
    [InlineData("item(a). item(one, two). item(b). item(a).")]
    public void BundledClausesPreserveOrderAndMultiplicityByArity(string source)
    {
        var library = new ProgramLoader.BundledLibrary(source, "example");
        using var engine = new PrologEngine();
        library.Load(engine.Program, engine.Machine, new ModuleTable(engine.Program.Modules));
        Assert.True(engine.Query("item(one, two), findall(X, item(X), [a,b,a])").Prove());
    }

    [Fact]
    public void BundledRulesResolveImportsSeparatelyForEachEngine()
    {
        var library = new ProgramLoader.BundledLibrary("item(first). item(X) :- supply(X). item(last).", "example");
        using var first = new PrologEngine();
        first.ConsultOrThrow(":- module(provider, []). supply(imported).", "provider.pl");
        var modules = new ModuleTable(first.Program.Modules);
        Assert.True(modules.TryImport("user", new PredicateIndicator("supply", 1), "provider", out _));
        library.Load(first.Program, first.Machine, modules);

        using var second = new PrologEngine();
        second.ConsultOrThrow("supply(local).", "local.pl");
        library.Load(second.Program, second.Machine, new ModuleTable(second.Program.Modules));
        Assert.True(first.Query("findall(X, item(X), [first,imported,last])").Prove());
        Assert.True(second.Query("findall(X, item(X), [first,local,last])").Prove());
    }

    [Fact]
    public void BundledClausesRespectAnExistingDynamicDeclaration()
    {
        var library = new ProgramLoader.BundledLibrary("item(a). item(b).", "example");
        using var engine = new PrologEngine();
        engine.ConsultOrThrow(":- dynamic(item/1). item(original).", "dynamic.pl");
        library.Load(engine.Program, engine.Machine, new ModuleTable(engine.Program.Modules));
        Assert.True(engine.Query("retract(item(a)), findall(X, item(X), [original,b])").Prove());
    }

    [Fact]
    public void BundledClausesAppendToAnExistingMultifilePredicate()
    {
        using var engine = new PrologEngine();
        var modules = new ModuleTable(engine.Program.Modules);
        modules.DeclareMultifile("user", new PredicateIndicator("item", 1));
        var first = new ProgramLoader.BundledLibrary("item(original).", "first");
        var second = new ProgramLoader.BundledLibrary("item(a). item(b).", "second");
        first.Load(engine.Program, engine.Machine, modules);
        second.Load(engine.Program, engine.Machine, modules);
        Assert.True(engine.Query("findall(X, item(X), [original,a,b])").Prove());
    }

    [Theory]
    [InlineData("atom_length(hello, N), write(N)", "5")]
    [InlineData("atom_length('', N), write(N)", "0")]
    [InlineData("atom_codes(abc, C), write(C)", "[97,98,99]")]
    [InlineData("atom_codes(A, [104,105]), write(A)", "hi")]
    [InlineData("atom_chars(abc, C), write(C)", "[a,b,c]")]
    [InlineData("atom_chars(A, [h,i]), write(A)", "hi")]
    [InlineData("char_code(a, C), write(C)", "97")]
    [InlineData("char_code(C, 98), write(C)", "b")]
    [InlineData("upcase_atom('hi there', A), write(A)", "HI THERE")]
    [InlineData("downcase_atom('HI', A), write(A)", "hi")]
    [InlineData("atom_concat(foo, bar, A), write(A)", "foobar")]
    [InlineData("atom_concat(A, bar, foobar), write(A)", "foo")]
    [InlineData("atom_length('123', N), write(N)", "3")]
    public void ConvertsText(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Theory]
    [InlineData("atom_number('42', N), write(N)", "42")]
    [InlineData("atom_number('-7', N), write(N)", "-7")]
    [InlineData("atom_number('- 1', N), write(N)", "-1")]
    [InlineData("atom_number('- /**/ 1', N), write(N)", "-1")]
    [InlineData("atom_codes(A, [39,45,39,49]), atom_number(A, N), write(N)", "-1")]
    [InlineData("atom_number('3.5', N), write(N)", "3.5")]
    [InlineData("atom_number('1.0e3', N), write(N)", "1000.0")]
    [InlineData("atom_number('0x1f', N), write(N)", "31")]
    [InlineData("atom_number('0b101', N), write(N)", "5")]
    [InlineData("atom_number('0o17', N), write(N)", "15")]
    [InlineData("atom_number(A, 42), write(A)", "42")]
    public void ParsesNumbers(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Theory]
    [InlineData("hello")]
    [InlineData("''")]
    [InlineData("'12a'")]
    [InlineData("'1.'")]
    [InlineData("'.5'")]
    [InlineData("'1 2'")]
    public void AtomNumberFailsOnTextThatIsNotANumber(string atom) =>
        Assert.Equal("no", PrologTestHost.RunGoal($"( atom_number({atom}, _) -> write(yes) ; write(no) )"));

    [Fact]
    public void NumberCodesRaisesASyntaxErrorRatherThanFailing()
    {
        // The distinction is the point of having both: atom_number/2 tests, number_codes/2 converts.
        Assert.Equal(
            "syntax_error(illegal_number)",
            PrologTestHost.RunGoal("catch(number_codes(_, [0'z, 0'z]), error(E, _), write(E))")
        );
    }

    [Fact]
    public void AtomConcatEnumeratesEverySplit() =>
        Assert.Equal("[-abc,a-bc,ab-c,abc-]", PrologTestHost.RunGoal("findall(A-B, atom_concat(A, B, abc), L), write(L)"));

    [Theory]
    [InlineData("sub_atom(hello, 1, 3, A, S), write(S/A)", "ell/1")]
    [InlineData("findall(S, sub_atom(abc, _, 2, _, S), L), write(L)", "[ab,bc]")]
    [InlineData("findall(B, sub_atom(banana, B, _, _, an), L), write(L)", "[1,3]")]
    [InlineData("findall(S, sub_atom(ab, _, _, _, S), L), write(L)", "[,a,ab,,b,]")]
    [InlineData("sub_atom(hello, 0, 2, _, S), write(S)", "he")]
    [InlineData("sub_atom(hello, B, 2, 0, S), write(B/S)", "3/lo")]
    public void FindsSubAtoms(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Theory]
    [InlineData("atomic_list_concat([a, b, c], A), write(A)", "abc")]
    [InlineData("atomic_list_concat([a, 1, 2.5], A), write(A)", "a12.5")]
    [InlineData("atomic_list_concat([a, b], '-', A), write(A)", "a-b")]
    [InlineData("atomic_list_concat(L, '-', 'a-b-c'), write(L)", "[a,b,c]")]
    [InlineData("atomic_list_concat(L, ', ', 'a, b'), write(L)", "[a,b]")]
    public void JoinsAndSplits(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Theory]
    [InlineData("length([a, b, c], N), write(N)", "3")]
    [InlineData("length(L, 2), L = [A, B], var(A), var(B), A \\== B, write(two)", "two")]
    [InlineData("append([a], [b], L), write(L)", "[a,b]")]
    [InlineData("findall(X-Y, append(X, Y, [a, b]), L), write(L)", "[[]-[a,b],[a]-[b],[a,b]-[]]")]
    [InlineData("reverse([a, b, c], L), write(L)", "[c,b,a]")]
    [InlineData("nth0(1, [a, b, c], E), write(E)", "b")]
    [InlineData("nth1(1, [a, b, c], E), write(E)", "a")]
    [InlineData("findall(I, nth0(I, [a, b], _), L), write(L)", "[0,1]")]
    [InlineData("last([a, b, c], E), write(E)", "c")]
    [InlineData("findall(X, member(X, [a, b]), L), write(L)", "[a,b]")]
    [InlineData("memberchk(b, [a, b, b]), write(yes)", "yes")]
    [InlineData("select(b, [a, b, c], R), write(R)", "[a,c]")]
    [InlineData("subtract([a, b, c], [b], R), write(R)", "[a,c]")]
    [InlineData("intersection([a, b], [b, c], R), write(R)", "[b]")]
    [InlineData("union([a, b], [b, c], R), write(R)", "[a,b,c]")]
    [InlineData("delete([a, b, a], a, R), write(R)", "[b]")]
    [InlineData("numlist(1, 4, L), write(L)", "[1,2,3,4]")]
    [InlineData("sum_list([1, 2, 3], S), write(S)", "6")]
    [InlineData("sumlist([], S), write(S)", "0")]
    [InlineData("sumlist([1+2, 4], S), write(S)", "7")]
    [InlineData("findall(ok, sumlist([1], 1.0), L), write(L)", "[]")]
    [InlineData("max_list([1, 9, 3], M), write(M)", "9")]
    [InlineData("min_list([1, 9, 3], M), write(M)", "1")]
    [InlineData("max_member(M, [a, c, b]), write(M)", "c")]
    [InlineData("min_member(M, [b, a, c]), write(M)", "a")]
    [InlineData("list_to_set([a, b, a, c], S), write(S)", "[a,b,c]")]
    [InlineData("flatten([a, [b, [c, []]]], F), write(F)", "[a,b,c]")]
    [InlineData("findall(P, permutation([a, b], P), L), write(L)", "[[a,b],[b,a]]")]
    [InlineData("pairs_keys_values([a-1, b-2], K, V), write(K/V)", "[a,b]/[1,2]")]
    [InlineData("pairs_keys([a-1, b-2], K), write(K)", "[a,b]")]
    [InlineData("pairs_values([a-1, b-2], V), write(V)", "[1,2]")]
    public void ProvidesTheListLibrary(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Theory]
    [InlineData("numlist(1.0, 3, _)", "type_error(integer,1.0)")]
    [InlineData("numlist(1, 3.0, _)", "type_error(integer,3.0)")]
    [InlineData("numlist(1.5, 3.5, _)", "type_error(integer,1.5)")]
    [InlineData("numlist(1, atom, _)", "type_error(integer,atom)")]
    [InlineData("numlist(_, 3, _)", "instantiation_error")]
    [InlineData("numlist(1, _, _)", "instantiation_error")]
    public void NumlistValidatesBothIntegerEndpoints(string goal, string expected) =>
        Assert.Equal(expected, PrologTestHost.RunGoal($"catch({goal}, error(E, _), write(E))"));

    [Theory]
    [InlineData("sum_list")]
    [InlineData("sumlist")]
    [InlineData("max_list")]
    [InlineData("min_list")]
    public void NumericListAggregatesRejectPartialListsWithoutClosingThem(string predicate)
    {
        Assert.Equal(
            "instantiation_error",
            PrologTestHost.RunGoal($"L = [1, 2|Tail], catch({predicate}(L, _), error(E, _), true), var(Tail), write(E)")
        );
    }

    [Fact]
    public void FindallWithATailDoesNotCallAReplacementAppend() =>
        Assert.Equal(
            "[a,b,c]",
            PrologTestHost.Run(
                """
                append(_, _, _) :- fail.
                :- initialization((findall(X, (X = a ; X = b), L, [c]), write(L))).
                """
            )
        );

    [Fact]
    public void LengthEnumeratesListsOfGrowingLength() =>
        Assert.Equal("[0,1,2,3]", PrologTestHost.RunGoal("findall(N, (between(0, 3, N), length(_, N)), L), write(L)"));

    [Theory]
    [InlineData("findall(N, between(0, 3, N), L), write(L)")]
    [InlineData("findall(N, (between(0, 3, N), true), L), write(L)")]
    [InlineData("findall(N, (between(0, 3, N), X = N), L), write(L)")]
    [InlineData("findall(N, (between(0, 3, N), X = []), L), write(L)")]
    [InlineData("findall(N, (between(0, 3, N), X = f(N)), L), write(L)")]
    [InlineData("findall(N, (between(0, 3, N), length(X, N)), L), write(L)")]
    public void MetaCalledConjunctionPreservesEveryNondeterministicAnswer(string goal) =>
        Assert.Equal("[0,1,2,3]", PrologTestHost.RunGoal(goal));

    [Theory]
    [InlineData("msort([c, a, b, a], L), write(L)", "[a,a,b,c]")]
    [InlineData("sort([c, a, b, a], L), write(L)", "[a,b,c]")]
    [InlineData("sort([2, 1.0, 1], L), write(L)", "[1.0,1,2]")]
    [InlineData("sort([1, 8.0, 2, 7.0], L), write(L)", "[7.0,8.0,1,2]")]
    [InlineData("sort(0, @>=, [1, 2, 2, 3], L), write(L)", "[3,2,2,1]")]
    [InlineData("sort(0, @>, [1, 2, 2, 3], L), write(L)", "[3,2,1]")]
    [InlineData("sort(2, @<, [f(1, b), f(2, a)], L), write(L)", "[f(2,a),f(1,b)]")]
    [InlineData("keysort([b-1, a-2, b-0], L), write(L)", "[a-2,b-1,b-0]")]
    [InlineData("predsort(compare, [c, a, b], L), write(L)", "[a,b,c]")]
    public void Sorts(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Fact]
    public void KeysortLeavesEqualKeysInTheirOriginalOrder() =>
        Assert.Equal("[a-1,a-2,a-3]", PrologTestHost.RunGoal("keysort([a-1, a-2, a-3], L), write(L)"));

    [Theory]
    [InlineData("sort([1|_], _)", "instantiation_error")]
    [InlineData("sort(atom, _)", "type_error(list,atom)")]
    [InlineData("sort([], atom)", "type_error(list,atom)")]
    [InlineData("keysort([_], _)", "instantiation_error")]
    [InlineData("keysort([not_a_pair], _)", "type_error(pair,not_a_pair)")]
    [InlineData("keysort([], atom)", "type_error(list,atom)")]
    [InlineData("keysort([], [not_a_pair])", "type_error(pair,not_a_pair)")]
    public void IsoSortsValidateBothListArguments(string goal, string expected) =>
        Assert.Equal(expected, PrologTestHost.RunGoal($"catch({goal}, error(E, _), write(E))"));

    [Fact]
    public void PredsortDropsElementsItsOrderCallsEqual()
    {
        // compare/3 on the second argument alone makes f(1,a) and f(2,a) equal, and predsort/3
        // keeps only the first of an equal run.
        Assert.Equal(
            "[f(1,a),f(3,b)]",
            PrologTestHost.Run(
                """
                by_second(O, T1, T2) :- arg(2, T1, A), arg(2, T2, B), compare(O, A, B).
                :- initialization((predsort(by_second, [f(1, a), f(2, a), f(3, b)], L), write(L))).
                """
            )
        );
    }

    [Theory]
    [InlineData("maplist(succ, [1, 2, 3], L), write(L)", "[2,3,4]")]
    [InlineData("maplist(atom, [a, b]), write(yes)", "yes")]
    [InlineData("include(integer, [a, 1, b, 2], L), write(L)", "[1,2]")]
    [InlineData("exclude(integer, [a, 1, b], L), write(L)", "[a,b]")]
    [InlineData("partition(integer, [a, 1, b], I, E), write(I/E)", "[1]/[a,b]")]
    [InlineData("foldl(plus, [1, 2, 3], 0, S), write(S)", "6")]
    [InlineData("once(member(X, [a, b])), write(X)", "a")]
    [InlineData("ignore(fail), write(yes)", "yes")]
    public void CallsGoalsWithExtraArguments(string goal, string expected) =>
        Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Fact]
    public void CallNAppendsArgumentsToACompoundGoal() =>
        Assert.Equal(
            "1+2+3",
            PrologTestHost.Run(
                """
                sum3(A, B, C) :- write(A), write(+), write(B), write(+), write(C).
                :- initialization(call(sum3(1), 2, 3)).
                """
            )
        );

    [Theory]
    [InlineData("aggregate_all(count, member(_, [a, b]), N), write(N)", "2")]
    [InlineData("aggregate_all(count(X), member(X, [a, b]), N), write(N)", "2")]
    [InlineData("aggregate_all(bag(X), member(X, [b, a, b]), L), write(L)", "[b,a,b]")]
    [InlineData("aggregate_all(set(X), member(X, [b, a, b]), L), write(L)", "[a,b]")]
    [InlineData("aggregate_all(sum(X), member(X, [1, 2, 3]), N), write(N)", "6")]
    [InlineData("aggregate_all(max(X), member(X, [1, 9, 3]), N), write(N)", "9")]
    [InlineData("aggregate_all(min(X), member(X, [1, 9, 3]), N), write(N)", "1")]
    public void Aggregates(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Fact]
    public void AggregateAllSumOfNothingIsZero() =>
        Assert.Equal("0", PrologTestHost.RunGoal("aggregate_all(sum(X), member(X, []), N), write(N)"));

    [Fact]
    public void AggregateAllMaxOfNothingFails() =>
        Assert.Equal("no", PrologTestHost.RunGoal("( aggregate_all(max(X), member(X, []), _) -> write(X) ; write(no) )"));

    [Theory]
    [InlineData("succ(3, N), write(N)", "4")]
    [InlineData("succ(N, 4), write(N)", "3")]
    [InlineData("plus(1, 2, N), write(N)", "3")]
    [InlineData("plus(1, N, 3), write(N)", "2")]
    [InlineData("plus(N, 2, 3), write(N)", "1")]
    public void CountsUpAndDown(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Fact]
    public void SuccOfNothingIsNotZero() =>
        Assert.Equal("no", PrologTestHost.RunGoal("( succ(_, 0) -> write(yes) ; write(no) )"));

    [Fact]
    public void CopyTermRenamesVariablesApartButKeepsTheirSharing() =>
        Assert.Equal("shared", PrologTestHost.RunGoal("copy_term(f(X, X), f(A, B)), A == B, A \\== X, write(shared)"));

    [Theory]
    [InlineData("term_variables(f(A, g(B), A), V), V == [A, B], write(yes)", "yes")]
    [InlineData("term_variables(foo, V), write(V)", "[]")]
    public void ReportsTermVariables(string goal, string expected) => Assert.Equal(expected, PrologTestHost.RunGoal(goal));

    [Fact]
    public void AConsultedDefinitionReplacesTheLibraryOne()
    {
        // Without this a program that defines its own member/2 would inherit the library's clauses
        // and get extra solutions, which is the failure mode a module system would otherwise prevent.
        Assert.Equal(
            "[mine]",
            PrologTestHost.Run(
                """
                member(mine, _).
                :- initialization((findall(X, member(X, [a, b]), L), write(L))).
                """
            )
        );
    }
}
