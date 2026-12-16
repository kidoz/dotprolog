using System.Text;
using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;
using PricingRules;

namespace AotAcceptance;

/// <summary>
/// The NativeAOT acceptance check from the product scope, as a runnable program.
/// </summary>
/// <remarks>
/// <para>
/// Published with <c>PublishAot=true</c>, this must run with no .NET runtime installed, load a
/// Prolog file it has never seen, compile it to bytecode, enumerate several solutions, change the
/// clause database, and exit cleanly — with no trimming or AOT warnings anywhere in the build.
/// </para>
/// <para>
/// The referenced PricingRules project is lowered to generated C# before Roslyn runs. This sample
/// installs those predicates into the same engine used for runtime consultation and exercises calls
/// in both directions.
/// </para>
/// </remarks>
internal static class Program
{
    /// <summary>Prolog consulted before the external file, standing in for a built-in library.</summary>
    private const string Embedded = """
        greeting('Hello from NativeAOT!').

        count_solutions(Goal, Template, N) :-
            findall(Template, Goal, L),
            length(L, N).
        """;

    private static bool ExerciseHostBoundaries()
    {
        using var engine = new PrologEngine { Output = TextWriter.Null };
        var deep = engine.ConsultText(new string('(', 20_000) + "a" + new string(')', 20_000) + ".", "deep.pl");
        if (deep.Success || deep.Diagnostics.Count != 1 || deep.Diagnostics[0].Id != DiagnosticIds.NestingLimitExceeded)
        {
            return false;
        }

        try
        {
            engine.Query("X = f(X)").FirstOrDefault();
            return false;
        }
        catch (PrologException error) when (error.Message.Contains("representation_error(cyclic_term)", StringComparison.Ordinal))
        {
            // Host marshalling must also reject cycles in a native executable.
        }

        if (!engine.Query("length(L,255), '$add_args'(host_limit,L,G), functor(G,host_limit,255)").Prove())
            return false;
        foreach (var arity in new[] { 256, 257 })
        {
            if (
                !engine
                    .Query(
                        $"catch((length(L,{arity}), '$add_args'(host_limit,L,_), fail), error(representation_error(max_arity),_), true)"
                    )
                    .Prove()
            )
                return false;
        }

        if (engine.RunGoal("(true;throw(ball);true)", out _) != RunResult.Success)
            return false;
        try
        {
            engine.Machine.Redo();
            return false;
        }
        catch (PrologException)
        {
            if (engine.Machine.Redo() != RunResult.Failure)
                return false;
        }

        engine.ConsultOrThrow("loop :- loop.", "loop.pl");
        if (engine.RunGoal("(true;with_output_to(atom(_),loop);true)", out _) != RunResult.Success)
            return false;
        using var cancellation = new CancellationTokenSource();
        engine.Machine.CancellationToken = cancellation.Token;
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(100));
        try
        {
            engine.Machine.Redo();
            return false;
        }
        catch (OperationCanceledException)
        {
            return !engine.Machine.IsRunning
                && !engine.Machine.HasAlternatives
                && ReferenceEquals(engine.Machine.Streams.UserOutput, engine.Machine.Streams.CurrentOutput)
                && engine.Machine.Redo() == RunResult.Failure;
        }
    }

    private static bool ExerciseRuntimePerformancePaths()
    {
        using var engine = new PrologEngine { Output = TextWriter.Null };
        engine.ConsultOrThrow(
            """
            :- dynamic transient/1.
            transient(live).
            churn(0, _) :- !.
            churn(N,I) :- assertz(transient(I)), retract(transient(I)), M is N-1, J is I+1, churn(M,J).
            ordered :-
                sort([f(2),f(1),f(2)], [f(1),f(2)]),
                keysort([f(2)-a,f(1)-b,f(2)-c], [f(1)-b,f(2)-a,f(2)-c]),
                X = f(X,1), Y = f(Y,2), compare(<,X,Y).
            """,
            "performance-paths.pl"
        );
        var host = new PrologHost(engine.Machine);
        var churn = host.Bind("churn", 2);
        var goal = engine.CompileGoal("ordered, transient(live)", out _);
        if (
            goal < 0
            || !host.Prove(churn, PrologInput.Integer(128), PrologInput.Integer(1))
            || engine.Machine.Run(goal) != RunResult.Success
        )
            return false;
        var code = engine.Program.CodeLength;
        var constants = engine.Program.ConstantCount;
        for (var batch = 1; batch <= 4; batch++)
        {
            if (
                !host.Prove(churn, PrologInput.Integer(128), PrologInput.Integer(batch * 128 + 1))
                || engine.Machine.Run(goal) != RunResult.Success
                || engine.Program.CodeLength != code
                || engine.Program.ConstantCount != constants
            )
                return false;
        }
        return host.CallAll(host.Bind("transient", 1), PrologInput.Output).Count() == 1;
    }

    private static int Main(string[] args)
    {
        // The acceptance script writes scratch files under fixed relative names. They belong in a
        // directory of this run's own, so nothing is left in the working directory and two runs
        // cannot overwrite each other's files. The path is resolved before the directory changes.
        string[] arguments = args.Length > 0 ? [Path.GetFullPath(args[0])] : [];
        var scratch = Directory.CreateTempSubdirectory("dotprolog-aot-");
        var previous = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = scratch.FullName;
            return Run(arguments);
        }
        finally
        {
            // Back first: a process cannot delete the directory it is running in on Windows.
            Environment.CurrentDirectory = previous;
            try
            {
                scratch.Delete(recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A file still held open keeps its directory. That must not replace the result of the run.
            }
        }
    }

    private static int Run(string[] args)
    {
        var path = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "acceptance.pl");
        using var engine = new PrologEngine();
        using var pricing = PricingModule.Create(engine);
        var maxAritySource = $"f({string.Join(",", Enumerable.Repeat("a", 256))})";

        if (
            !ExerciseHostBoundaries()
            || !ExerciseRuntimePerformancePaths()
            || !ExerciseSystemErrors()
            || pricing.Discount(100.0, 10) != 90.0
        )
        {
            return 1;
        }

        if (!Report(engine.ConsultText(Embedded, "embedded"), "embedded library"))
        {
            return 1;
        }

        // Everything from here on is decided at run time, inside a fully native executable.
        var script = $$"""
            :- op(650, xfx, native_quoted).
            :- initialization(main).

            native_noncallable_body :- 4.
            native_unreached_noncallable_body :- fail, 4.
            native_quoted_fact(left 'native_quoted' right).
            native_escape('\x41\').
            native_octal_escape('a\123\b').
            native_backquoted(`native`).
            native_extended_atom(ǅelta).
            runtime_value(native).

            main :-
                greeting(G), write(G), nl,
                tier(1200, gold),
                compiled_runtime(native),
                write(compiled_cross_paths), nl,
                foreign_echo(foreign_from_consulted),

                consult('{{path.Replace("\\", "\\\\", StringComparison.Ordinal)}}'),

                count_solutions(colour(_), _, Total),
                write(colours(Total)), nl,

                findall(C, colour(C), Cs), write(Cs), nl,

                % Meta-called control is lowered to VM bytecode after startup. Its cut must commit
                % inside the meta-call without relying on JIT compilation.
                findall(X, call((member(X, [first, second]), !)), Committed),
                write(Committed), nl,

                assertz(stored(second)),
                assertz(stored(third)),
                findall(S, stored(S), Before), write(Before), nl,

                retract(stored(second)),
                findall(S2, stored(S2), After), write(After), nl,

                catch(no_such_predicate, error(existence_error(procedure, _), _), write(caught)), nl,

                % The standard library is compiled at engine construction, so it has to survive
                % trimming and work in a native image like everything else here.
                msort([c, a, b], Sorted), write(Sorted), nl,
                maplist(upcase_atom, Sorted, Upper), write(Upper), nl,
                findall(NativeItem, member(NativeItem, [a, b]), [a | NativeTail]),
                NativeTail == [b],
                catch(
                    findall(_, fail, atom),
                    error(type_error(list, atom), _),
                    FindallListCaught = true),
                FindallListCaught == true,
                catch(
                    bagof(_, true, atom),
                    error(type_error(list, atom), _),
                    BagofListCaught = true),
                BagofListCaught == true,
                catch(
                    setof(_, true, atom),
                    error(type_error(list, atom), _),
                    SetofListCaught = true),
                SetofListCaught == true,
                write(all_solutions_errors), nl,
                aggregate_all(sum(N), member(N, [1, 2, 3]), Sum),
                format("sum=~d~n", [Sum]),
                format(atom(Aligned), "~w~t~8|~d", [row, 7]), write(Aligned), nl,

                % ISO arithmetic uses the same evaluator after NativeAOT trimming.
                Rounded is round(-1.5), Quotient is 6 / 3, Sine is sin(0),
                format("arithmetic=~w,~w,~w~n", [Rounded, Quotient, Sine]),
                catch(_ is 0.0 / 0.0, error(evaluation_error(zero_divisor), _), write(arithmetic_error)), nl,
                min(9007199254740993, 9007199254740992) =:= 9007199254740992,
                max(1<<2000, 1<<2001) =:= 1<<2001,
                once((call_cleanup(member(_, [a,b]), CutDone = yes), !, CutDone == yes)),
                \ 10 =:= -11,
                -10 \/ 12 =:= -2,
                -10 /\ 12 =:= 4,
                xor(-10, 12) =:= -6,
                -16 << 2 =:= -64,
                -16 >> 2 =:= -4,
                write(bitwise_implementation_defined), nl,

                % Occurs-check unification is iterative and must survive NativeAOT trimming.
                \+ unify_with_occurs_check(Cycle, f(Cycle)), var(Cycle),
                set_prolog_flag(occurs_check, error),
                catch(-OccursVar = OccursVar, error(OccursError, OccursContext), true),
                OccursError == representation_error(term), OccursContext = occurs_check(OccursV, OccursT),
                var(OccursVar), var(OccursV), OccursT == -OccursV,
                \+ unify_with_occurs_check(CheckedVar, -CheckedVar), var(CheckedVar),
                set_prolog_flag(occurs_check, false),
                write(occurs_check), nl,

                % ISO repeat/0 retains its infinite retry point in the native runtime.
                assertz(native_repeat_count(0)),
                repeat,
                retract(native_repeat_count(RepeatCount)),
                NextRepeatCount is RepeatCount + 1,
                assertz(native_repeat_count(NextRepeatCount)),
                NextRepeatCount >= 3,
                !,
                retractall(native_repeat_count(_)),
                write(repeat_control), nl,

                % Compiled non-callable bodies raise at execution and remain catchable.
                catch(
                    native_noncallable_body,
                    error(type_error(callable, 4), _),
                    NonCallableCaught = true),
                NonCallableCaught == true,
                \+ native_unreached_noncallable_body,
                write(compiled_goal_errors), nl,

                % Meta-control validates executed goals and the resulting call/N arity.
                catch(once(_), error(instantiation_error, _), OnceGoalCaught = true),
                OnceGoalCaught == true,
                catch(
                    catch(4, never, true),
                    error(type_error(callable, 4), _),
                    CatchGoalCaught = true),
                CatchGoalCaught == true,
                catch(
                    catch(throw(native_ball), native_ball, 4),
                    error(type_error(callable, 4), _),
                    RecoveryGoalCaught = true),
                RecoveryGoalCaught == true,
                functor(NativeCallFact, native_call_limit, 255),
                assertz(NativeCallFact),
                functor(NativeAllowedCall, native_call_limit, 248),
                call(NativeAllowedCall, a, b, c, d, e, f, g),
                abolish(native_call_limit/255),
                functor(NativeOversizedCall, native_call_limit, 249),
                catch(
                    call(NativeOversizedCall, a, b, c, d, e, f, g),
                    error(representation_error(max_arity), _),
                    CallArityCaught = true),
                CallArityCaught == true,
                write(control_error_audit), nl,

                % Predicate enumeration uses explicit program metadata, never reflection.
                assertz(inspected(value)),
                current_predicate(inspected/1), \+ current_predicate(write/1),
                write(predicate_info), nl,

                % ISO flags own runtime state explicitly and continue to work after trimming.
                % The count is the eight valued ISO flags plus the occurs_check extension flag;
                % it changes whenever the flag inventory does, deliberately. Integers are
                % unbounded, so max_integer and min_integer have no value.
                current_prolog_flag(bounded, false),
                current_prolog_flag(char_conversion, on),
                catch((current_prolog_flag(no_such_flag, _), fail), error(domain_error(prolog_flag, no_such_flag), _), true),
                catch((set_prolog_flag(double_quotes, string), fail), error(domain_error(flag_value, double_quotes+string), _), true),
                findall(FlagName, current_prolog_flag(FlagName, _), FlagNames),
                length(FlagNames, 9),
                memberchk(occurs_check, FlagNames),
                \+ current_prolog_flag(max_integer, _),
                catch(
                    set_prolog_flag(max_integer, 0),
                    error(domain_error(flag_value, max_integer+0), _),
                    MaxIntegerFlagCaught = true),
                MaxIntegerFlagCaught == true,
                catch(
                    set_prolog_flag(max_arity, 255),
                    error(permission_error(modify, flag, max_arity), _),
                    MaxArityFlagCaught = true),
                MaxArityFlagCaught == true,
                set_prolog_flag(unknown, fail), \+ native_missing_predicate,
                set_prolog_flag(unknown, error),
                set_prolog_flag(double_quotes, atom),
                atom_codes(Quoted, [34, 110, 97, 116, 105, 118, 101, 34]),
                read_term_from_atom(Quoted, native, []),
                set_prolog_flag(double_quotes, codes),
                write(prolog_flags), nl,

                % Character conversion owns explicit versioned state and feeds runtime term parsing.
                char_conversion(z, x), current_char_conversion(z, x),
                set_prolog_flag(char_conversion, on),
                atom_codes(ConvertedSource, [102, 105, 122, 122]),
                read_term_from_atom(ConvertedSource, fixx, []),
                char_code(SingleQuote, 39), char_code(DoubleQuote, 34), char_code(Backquote, 96),
                char_conversion(SingleQuote, x), char_conversion(DoubleQuote, x),
                char_conversion(Backquote, x),
                atom_codes(QuotedSource, [39, 122, 39]),
                read_term_from_atom(QuotedSource, z, []),
                set_prolog_flag(double_quotes, atom),
                atom_codes(DoubleQuotedSource, [34, 122, 34]),
                read_term_from_atom(DoubleQuotedSource, z, []),
                atom_codes(BackquotedSource, [96, 122, 96]),
                read_term_from_atom(BackquotedSource, z, []),
                set_prolog_flag(double_quotes, codes),
                char_conversion(a, x),
                atom_codes(CharacterCodeSource, [48, 39, 97]),
                read_term_from_atom(CharacterCodeSource, 97, []),
                set_prolog_flag(char_conversion, off),
                char_conversion(z, z), \+ current_char_conversion(z, _),
                char_conversion(SingleQuote, SingleQuote),
                char_conversion(DoubleQuote, DoubleQuote),
                char_conversion(Backquote, Backquote),
                char_conversion(a, a),
                write(character_conversion), nl,

                % ISO delimited hexadecimal and octal escapes survive native publication.
                native_escape('A'),
                native_octal_escape(aSb),
                NativeEscapedCode is 0'\101\,
                NativeEscapedCode =:= 65,
                atom_codes(NativeEscapedSource, [39, 92, 120, 52, 49, 92, 39]),
                read_term_from_atom(NativeEscapedSource, 'A', []),
                atom_codes(NativeQuoteText, [48,39,39]), atom_chars(NativeQuoteText, NativeQuoteChars),
                catch(number_chars(_, NativeQuoteChars), error(syntax_error(_), _), NativeQuoteCaught = yes),
                NativeQuoteCaught == yes,
                catch(number_codes(0, [48,39,92,48]), error(syntax_error(_), _), NativeZeroCaught = yes),
                NativeZeroCaught == yes,
                number_codes(39, [48,39,39,39]), number_codes(0, [48,39,92,48,92]),
                write(numeric_escape_syntax), nl,

                % ISO backquoted names and quoted control-character rules remain catchable.
                native_backquoted(native),
                atom_codes(BackquotedDeleteSource, [96, 92, 49, 55, 55, 92, 96]),
                read_term_from_atom(BackquotedDeleteSource, DeleteAtom, []),
                atom_codes(DeleteAtom, [127]),
                atom_codes(RawQuotedLayoutSource, [96, 114, 97, 119, 9, 108, 97, 121, 111, 117, 116, 96]),
                catch(
                    read_term_from_atom(RawQuotedLayoutSource, _, []),
                    error(syntax_error('DPL0011'), _),
                    RawQuotedLayoutCaught = true),
                RawQuotedLayoutCaught == true,
                write(quoted_token_syntax), nl,

                % Extended source classes are explicit and never leak host lexer exceptions.
                native_extended_atom(ǅelta),
                atom_codes(NonAsciiDigitSource, [1633]),
                catch(
                    read_term_from_atom(NonAsciiDigitSource, _, []),
                    error(syntax_error('DPL0001'), _),
                    NonAsciiDigitCaught = true),
                NonAsciiDigitCaught == true,
                write(extended_character_syntax), nl,

                % ISO read options retain source order, sharing, and named-singleton identity.
                read_term_from_atom('f(A,B,A,_C,_)', ReadOptionsTerm,
                    [variables(ReadVariables), singletons(ReadSingletons)]),
                ReadOptionsTerm = f(ReadA, ReadB, ReadA, ReadC, ReadAnonymous),
                ReadVariables = [ReadA, ReadB, ReadC, ReadAnonymous],
                ReadSingletons = ['B'=ReadB, '_C'=ReadC],
                write(read_options), nl,

                % Invalid read options are rejected before they can consume the next stream term.
                open('dotprolog-aot-read-options.tmp', write, ReadOptionOut),
                write(ReadOptionOut, 'first .'), close(ReadOptionOut),
                open('dotprolog-aot-read-options.tmp', read, ReadOptionIn),
                catch(
                    read_term(ReadOptionIn, _, [nonsense(x)]),
                    error(domain_error(read_option, nonsense(x)), _),
                    true),
                read(ReadOptionIn, first), close(ReadOptionIn),
                write(read_option_validation), nl,

                % Unbounded integers and rationals survive trimming: literals of any length
                % read exactly, arithmetic promotes and demotes, and rdiv stays exact.
                read_term_from_atom('999999999999999999999999999999', BigLiteral, []),
                BigLiteral =:= 10 ^ 30 - 1,
                BigProduct is BigLiteral + 1,
                BigProduct =:= 10 ^ 30,
                BigProduct - BigProduct + 7 =:= 7,
                HalfRatio is 1 rdiv 2,
                HalfRatio == 1r2,
                write(unbounded_number_representations), nl,

                % Runtime reading enforces the same maximum arity in the native image.
                catch(
                    read_term_from_atom('{{maxAritySource}}', _, []),
                    error(representation_error(max_arity), _),
                    MaxArityCaught = true),
                MaxArityCaught == true,
                write(max_arity_representation_error), nl,

                % Oversized float literals remain finite-only runtime input after trimming.
                catch(
                    read_term_from_atom('1.0e9999', _, []),
                    error(representation_error(max_float), _),
                    FloatOverflowCaught = true),
                FloatOverflowCaught == true,
                catch(
                    number_codes(_, [45,49,46,48,101,52,48,48]),
                    error(representation_error(min_float), _),
                    NegativeOverflowCaught = true),
                NegativeOverflowCaught == true,
                read_term_from_atom('1.0e-9999', Underflow, []), Underflow =:= 0.0,
                catch(
                    read_term_from_atom('1e2', _, []),
                    error(syntax_error(_), _),
                    ExponentWithoutPointCaught = true),
                ExponentWithoutPointCaught == true,
                \+ atom_number('1e2', _),
                catch(
                    number_codes(_, [49, 101, 50]),
                    error(syntax_error(illegal_number), _),
                    NumberExponentCaught = true),
                NumberExponentCaught == true,
                write(float_read_limits), nl,

                % halt/1 validates its ISO input mode before it can stop the native process.
                catch(halt(_), error(instantiation_error, _), HaltVariableCaught = true),
                HaltVariableCaught == true,
                catch(halt(stopped), error(type_error(integer, stopped), _), HaltTypeCaught = true),
                HaltTypeCaught == true,
                write(halt_status_errors), nl,

                % compare/3 validates the ISO order domain in the native image.
                catch(compare(1, a, b), error(type_error(atom, 1), _), CompareTypeCaught = true),
                CompareTypeCaught == true,
                catch(compare(foo, a, b), error(domain_error(order, foo), _), CompareDomainCaught = true),
                CompareDomainCaught == true,
                write(compare_order_errors), nl,

                % arg/3 preserves ISO instantiation and negative-index errors after trimming.
                catch(arg(1, _, _), error(instantiation_error, _), ArgTermCaught = true),
                ArgTermCaught == true,
                catch(
                    arg(-1, native_arg(value), _),
                    error(domain_error(not_less_than_zero, -1), _),
                    ArgIndexCaught = true),
                ArgIndexCaught == true,
                write(arg_errors), nl,

                % Term construction enforces list shape, atomic heads, and the advertised arity.
                catch(
                    (_ =.. [native | invalid_tail]),
                    error(type_error(list, [native | invalid_tail]), _),
                    UnivListCaught = true),
                UnivListCaught == true,
                catch(
                    (_ =.. [native(value)]),
                    error(type_error(atomic, native(value)), _),
                    UnivHeadCaught = true),
                UnivHeadCaught == true,
                functor(NativeMaximum, native_functor, 255),
                functor(NativeMaximum, native_functor, NativeArity),
                NativeArity =:= 255,
                catch(
                    functor(_, native_functor, 256),
                    error(representation_error(max_arity), _),
                    FunctorArityCaught = true),
                FunctorArityCaught == true,
                length(NativeUnivArgs, 256),
                catch(
                    (_ =.. [native_univ | NativeUnivArgs]),
                    error(representation_error(max_arity), _),
                    UnivArityCaught = true),
                UnivArityCaught == true,
                write(term_construction_errors), nl,

                % Atomic processing preserves ISO modes, domains, and exception terms in native code.
                catch(atom_length(1, _), error(type_error(atom, 1), _), AtomLengthCaught = true),
                AtomLengthCaught == true,
                catch(
                    atom_concat(_, native, _),
                    error(instantiation_error, _),
                    AtomConcatCaught = true),
                AtomConcatCaught == true,
                catch(
                    sub_atom(native, -1, _, _, _),
                    error(domain_error(not_less_than_zero, -1), _),
                    SubAtomCaught = true),
                SubAtomCaught == true,
                catch(atom_chars(1.0, _), error(type_error(atom, 1.0), _), AtomCharsCaught = true),
                AtomCharsCaught == true,
                catch(
                    number_codes(_, [51, 32]),
                    error(syntax_error(illegal_number), _),
                    NumberCodesCaught = true),
                NumberCodesCaught == true,
                catch(
                    (NativeChars = ['1'|NativeChars], number_chars(_, NativeChars)),
                    error(type_error(list, CharsCulprit), _),
                    CyclicCharsCaught = true),
                CyclicCharsCaught == true,
                var(NativeChars), nonvar(CharsCulprit),
                CharsCulprit = ['1'|CharsTail], CharsCulprit == CharsTail,
                catch(
                    (NativeCodes = [49|NativeCodes], number_codes(1, NativeCodes)),
                    error(type_error(list, CodesCulprit), _),
                    CyclicCodesCaught = true),
                CyclicCodesCaught == true,
                var(NativeCodes), nonvar(CodesCulprit),
                CodesCulprit = [49|CodesTail], CodesCulprit == CodesTail,
                write(atomic_processing_errors), nl,

                % current_op/3 validates bound ISO filter domains before enumeration.
                catch(
                    current_op(a, _, _),
                    error(domain_error(operator_priority, a), _),
                    CurrentOpPriorityCaught = true),
                CurrentOpPriorityCaught == true,
                catch(current_op(_, _, 1), error(type_error(atom, 1), _), CurrentOpNameCaught = true),
                CurrentOpNameCaught == true,
                write(current_op_filter_errors), nl,

                % Operator enumeration retains the table version from its first solution.
                op(333, xfx, native_snapshot_old),
                findall(
                    OldName,
                    (current_op(_, _, OldName), op(0, xfx, native_snapshot_old)),
                    OldOperatorNames),
                member(native_snapshot_old, OldOperatorNames),
                findall(
                    NewName,
                    (current_op(_, _, NewName), op(333, xfx, native_snapshot_new)),
                    NewOperatorNames),
                \+ member(native_snapshot_new, NewOperatorNames),
                op(0, xfx, native_snapshot_new),
                write(current_op_snapshot), nl,

                % Quoting an operator name does not suppress its ISO operator role.
                native_quoted_fact(native_quoted(left, right)),
                read_term_from_atom(
                    'left ''native_quoted'' right',
                    native_quoted(left, right),
                    []),
                write(quoted_operator_syntax), nl,

                % Database inspection and removal preserve ISO procedure permissions after trimming.
                catch(
                    clause(greeting(_), _),
                    error(permission_error(access, private_procedure, greeting/1), _),
                    ClausePrivateCaught = true),
                ClausePrivateCaught == true,
                catch(
                    clause(native_absent(_), 4),
                    error(type_error(callable, 4), _),
                    ClauseBodyCaught = true),
                ClauseBodyCaught == true,
                catch(
                    retract(greeting(_)),
                    error(permission_error(modify, static_procedure, greeting/1), _),
                    RetractStaticCaught = true),
                RetractStaticCaught == true,
                write(database_permission_errors), nl,

                % Open streams and their ISO metadata are explicit runtime state, not reflection.
                current_input(NativeInput), current_stream(NativeInput),
                stream_property(NativeInput, mode(read)),
                stream_property(NativeInput, input),
                stream_property(NativeInput, type(text)),
                stream_property(NativeInput, reposition(false)),
                write(stream_properties), nl,

                % Bound current-stream queries reject non-stream terms in the native image too.
                catch(
                    (current_output(not_a_stream), CurrentStreamDomainCaught = false),
                    error(domain_error(stream, not_a_stream), _),
                    CurrentStreamDomainCaught = true),
                CurrentStreamDomainCaught == true,
                write(current_stream_domains), nl,

                % Character-code I/O shares the stream path and must preserve peek and EOF in AOT.
                open('dotprolog-aot-code.tmp', write, CodeOut),
                put_code(CodeOut, 65), put_code(CodeOut, 79), put_code(CodeOut, 84), close(CodeOut),
                open('dotprolog-aot-code.tmp', read, CodeIn),
                get_code(CodeIn, 65), peek_code(CodeIn, 79),
                get_code(CodeIn, 79), get_code(CodeIn, 84), get_code(CodeIn, -1), close(CodeIn),
                write(code_io), nl,

                % EOF policy and close options are explicit stream state in the native image.
                open('dotprolog-aot-code.tmp', read, ErrorEof, [eof_action(error)]),
                get_code(ErrorEof, 65), get_code(ErrorEof, 79), get_code(ErrorEof, 84), get_code(ErrorEof, -1),
                catch(
                    (get_code(ErrorEof, _), EofErrorCaught = false),
                    error(permission_error(input, past_end_of_stream, _), _),
                    EofErrorCaught = true),
                EofErrorCaught == true,
                close(ErrorEof, [force(true)]),
                open('dotprolog-aot-code.tmp', read, ResetEof, [eof_action(reset)]),
                get_code(ResetEof, 65), get_code(ResetEof, 79), get_code(ResetEof, 84), get_code(ResetEof, -1),
                stream_property(ResetEof, end_of_stream(past)),
                peek_code(ResetEof, -1),
                stream_property(ResetEof, end_of_stream(at)),
                close(ResetEof, [force(false)]),
                write(stream_eof_actions), nl,

                % Open rejects bound outputs and alias collisions before touching another file.
                catch(
                    (open('dotprolog-aot-invalid.tmp', write, already_bound), OpenOutputCaught = false),
                    error(uninstantiation_error(already_bound), _),
                    OpenOutputCaught = true),
                OpenOutputCaught == true,
                open('dotprolog-aot-alias.tmp', write, AliasOut, [alias(native_shared)]),
                catch(
                    (open('dotprolog-aot-duplicate.tmp', write, _, [alias(native_shared)]),
                        AliasErrorCaught = false),
                    error(permission_error(open, source_sink, alias(native_shared)), _),
                    AliasErrorCaught = true),
                AliasErrorCaught == true,
                close(AliasOut, [force(true)]),
                write(stream_open_errors), nl,

                % Source/sink is an ISO domain, including after the runtime is trimmed.
                catch(
                    (open(source(file), read, _), SourceSinkDomainCaught = false),
                    error(domain_error(source_sink, source(file)), _),
                    SourceSinkDomainCaught = true),
                SourceSinkDomainCaught == true,
                write(source_sink_domains), nl,

                % OS-invalid path atoms stay inside the ISO source/sink error boundary.
                atom_codes(InvalidSourceSink, [0]),
                catch(
                    (open(InvalidSourceSink, read, _), InvalidSourceSinkCaught = false),
                    error(domain_error(source_sink, InvalidSourceSink), _),
                    InvalidSourceSinkCaught = true),
                InvalidSourceSinkCaught == true,
                write(invalid_source_sink_paths), nl,

                % Option shape, stream domains, and option semantics follow ISO error priority.
                catch(
                    (open(1, sideways, bound, []), OpenPriorityCaught = false),
                    error(uninstantiation_error(bound), _),
                    OpenPriorityCaught = true),
                OpenPriorityCaught == true,
                catch(
                    (close(no_such_stream, [bad]), ClosePriorityCaught = false),
                    error(domain_error(close_option, bad), _),
                    ClosePriorityCaught = true),
                ClosePriorityCaught == true,
                catch(
                    (read_term(no_such_stream, _, [bad]), ReadPriorityCaught = false),
                    error(domain_error(read_option, bad), _),
                    ReadPriorityCaught = true),
                ReadPriorityCaught == true,
                catch(
                    (write_term(f(1), x, atom), WritePriorityCaught = false),
                    error(type_error(list, atom), _),
                    WritePriorityCaught = true),
                WritePriorityCaught == true,
                write(stream_option_error_priority), nl,

                % Permission culprits stay as stream designators, and malformed handles never wrap.
                catch(
                    (set_input(user_output), StreamPermissionCaught = false),
                    error(permission_error(input, stream, user_output), _),
                    StreamPermissionCaught = true),
                StreamPermissionCaught == true,
                catch(
                    (set_input('$stream'(-1)), StreamDomainCaught = false),
                    error(domain_error(stream_or_alias, '$stream'(-1)), _),
                    StreamDomainCaught = true),
                StreamDomainCaught == true,
                write(stream_error_terms), nl,

                % Bound character-input modes are validated before the stream is consumed.
                open('dotprolog-aot-code.tmp', read, CharacterMode),
                catch(
                    (get_char(CharacterMode, invalid), CharacterModeCaught = false),
                    error(type_error(in_character, invalid), _),
                    CharacterModeCaught = true),
                CharacterModeCaught == true,
                get_char(CharacterMode, 'A'),
                close(CharacterMode),
                write(character_input_modes), nl,

                % ISO value checks precede stream lookup, while an explicit stream variable wins first.
                catch(
                    (get_char(no_such_stream, bad), CharacterPriorityCaught = false),
                    error(type_error(in_character, bad), _),
                    CharacterPriorityCaught = true),
                CharacterPriorityCaught == true,
                catch(
                    (put_byte(_, 256), BytePriorityCaught = false),
                    error(instantiation_error, _),
                    BytePriorityCaught = true),
                BytePriorityCaught == true,
                write(primitive_io_error_priority), nl,
                write(stream_system_errors), nl,

                % ISO write_term/3 and numbervars options stay explicitly registered after trimming.
                with_output_to(atom(NumberedOutput),
                    write_term('$VAR'(27), [numbervars(true), quoted(true)])),
                NumberedOutput == 'B1',
                catch(
                    (write_term(x, [quoted(on)]), WriteOptionCaught = false),
                    error(domain_error(write_option, quoted(on)), _),
                    WriteOptionCaught = true),
                WriteOptionCaught == true,
                open('dotprolog-aot-write-term.tmp', write, WriteTermOut),
                write_term(WriteTermOut, '$VAR'(26), [numbervars(true)]),
                close(WriteTermOut),
                open('dotprolog-aot-write-term.tmp', read, WriteTermIn),
                get_char(WriteTermIn, 'A'), get_char(WriteTermIn, '1'),
                get_char(WriteTermIn, end_of_file), close(WriteTermIn),
                write(term_write_options), nl,

                % Binary streams and byte predicates use raw storage without reflection or encoding.
                open('dotprolog-aot-byte.tmp', write, ByteOut, [type(binary)]),
                stream_property(ByteOut, type(binary)),
                put_byte(ByteOut, 0), put_byte(ByteOut, 128), put_byte(ByteOut, 255), close(ByteOut),
                open('dotprolog-aot-byte.tmp', read, ByteIn, [type(binary)]),
                get_byte(ByteIn, 0), peek_byte(ByteIn, 128),
                get_byte(ByteIn, 128), get_byte(ByteIn, 255), get_byte(ByteIn, -1), close(ByteIn),
                write(byte_io), nl,

                % Opaque positions restore seekable streams without depending on runtime metadata.
                open('dotprolog-aot-position.tmp', write, PositionOut, [type(binary)]),
                stream_property(PositionOut, reposition(true)),
                put_byte(PositionOut, 1),
                stream_property(PositionOut, position(SavedPosition)),
                put_byte(PositionOut, 2), put_byte(PositionOut, 3),
                set_stream_position(PositionOut, SavedPosition), put_byte(PositionOut, 9), close(PositionOut),
                open('dotprolog-aot-position.tmp', read, PositionIn, [type(binary)]),
                get_byte(PositionIn, 1), get_byte(PositionIn, 9), get_byte(PositionIn, 3), close(PositionIn),
                write(stream_position), nl,

                % An operator declared at run time, in a native image, changing how a term prints.
                op(700, xfx, likes),
                write(likes(alice, bob)), nl,
                write_canonical(1 + 2 * 3), nl,
                write_canonical([1,2,3]), nl,

                % A grammar consulted from the external file, translated inside the native image.
                phrase(number(N), "427"), write(N), nl,

                % Streams: a file written, read back as a term, and output captured — all of which
                % need the reader, which a native image has to carry with it.
                with_output_to(atom(Captured), write(captured(1+2))),
                open('dotprolog-aot.tmp', write, Out), write(Out, Captured), write(Out, ' .'), close(Out),
                open('dotprolog-aot.tmp', read, In), read(In, Read), close(In),
                write(Read), nl,

                open('dotprolog-aot-read-boundary.tmp', write, BoundaryOut),
                write(BoundaryOut, 'a. tail'), close(BoundaryOut),
                open('dotprolog-aot-read-boundary.tmp', read, BoundaryIn),
                read(BoundaryIn, a), get_char(BoundaryIn, ' '), get_char(BoundaryIn, t), close(BoundaryIn),
                write(read_boundary), nl,

                write(done), nl.
            """;

        if (!Report(engine.ConsultText(script, "acceptance"), "acceptance script"))
        {
            return 1;
        }

        try
        {
            var result = engine.RunPendingGoals();
            Console.Out.Flush();
            return result == RunResult.Success ? 0 : 2;
        }
        catch (PrologException error)
        {
            Console.Error.WriteLine($"uncaught: {error.Message}");
            return 3;
        }
    }

    private static bool Report(LoadResult loaded, string what)
    {
        foreach (var diagnostic in loaded.Diagnostics)
        {
            Console.Error.WriteLine($"{what}: {diagnostic}");
        }

        return loaded.Success;
    }

    private static bool ExerciseSystemErrors()
    {
        using var engine = new PrologEngine { Input = new FailingReader() };
        if (
            engine.RunGoal("catch(get_char(_), error(system_error, _), true)", out var inputDiagnostics) != RunResult.Success
            || inputDiagnostics.Count != 0
        )
        {
            return false;
        }

        engine.Output = new FailingWriter();
        if (
            engine.RunGoal("catch(write(native), error(system_error, _), true)", out var outputDiagnostics) != RunResult.Success
            || outputDiagnostics.Count != 0
        )
        {
            return false;
        }

        engine.Output = new DisposedWriter();
        return engine.RunGoal(
                "catch(close(user_output, [force(false)]), error(system_error, _), true), " + "close(user_output, [force(true)])",
                out var closeDiagnostics
            ) == RunResult.Success
            && closeDiagnostics.Count == 0;
    }

    private sealed class FailingReader : TextReader
    {
        public override int Read() => throw new IOException("native input failure");
    }

    private sealed class FailingWriter : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(string? value) => throw new IOException("native output failure");
    }

    private sealed class DisposedWriter : StringWriter
    {
        public override void Flush() => throw new ObjectDisposedException(nameof(DisposedWriter));
    }
}
