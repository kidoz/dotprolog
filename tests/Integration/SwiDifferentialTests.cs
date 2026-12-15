using System.Globalization;
using DotProlog.Compiler;
using DotProlog.Runtime;

namespace Integration.Tests;

/// <summary>
/// Compares DotProlog output with an optional local SWI-Prolog installation.
/// Goals with documented differences check each engine's expected output separately.
/// The DotProlog checks also run when the SWI comparisons are disabled.
/// </summary>
/// <remarks>
/// Corpus goals must be deterministic, write their entire observable result, and stay inside the
/// surface the SWI compatibility ledger claims: no double-quoted text (the systems' defaults
/// differ), no error contexts (only the formal <c>error/2</c> argument is portable), and no
/// SWI-only spellings.
/// </remarks>
public sealed partial class SwiDifferentialTests
{
    private const string OptInVariable = "DOTPROLOG_RUN_SWI_DIFFERENTIAL_TESTS";
    private const string RationalSort = "msort([1r2, 2, 1, 3r2, foo], L), write(L)";
    private const string AtomFormatTypeError = "catch(format(atom(_), '~a', [42]), error(E, _), true), writeq(E)";
    private const string UnicodeFormatCharacter =
        "findall(T, (member(T, [graph, print, punct, cntrl]), code_type(0x200B, T)), L), write(L)";

    public static readonly TheoryData<string> Corpus = new(
        "assertz(probe(a)), assertz(probe(b)), findall(X, (clause(probe(X), true), (X == a -> abolish(probe/1) ; true)), Xs), write(Xs)",
        "assertz(probe(a)), assertz(probe(b)), findall(X, (retract(probe(X)), (X == a -> abolish(probe/1) ; true)), Xs), write(Xs)",
        "findall(X, phrase(user:([pre], ([X] ; [X]), !), [pre,x]), L), write(L)",
        "ord_union([a, c], [b, c, d], U), write(U)",
        "ord_subtract([a, b, c], [b], D), write(D)",
        "ord_intersection([a, b, c], [b, d], I), write(I)",
        "list_to_ord_set([c, a, b, a], S), write(S)",
        "( ord_memberchk(b, [a, b, c]) -> write(yes) ; write(no) )",
        "catch(memberchk(a, foo), error(E, _), true), writeq(E)",
        "catch(memberchk(a, 2), error(E, _), true), writeq(E)",
        "catch(memberchk(a, [b|2]), error(E, _), true), writeq(E)",
        "catch(memberchk(a, [b, c|2]), error(E, _), true), writeq(E)",
        "( memberchk(a, [a|2]) -> write(yes) ; write(no) )",
        "( memberchk(X, [a|2]), X == a -> write(yes) ; write(no) )",
        "( memberchk(c, [a, b]) -> write(yes) ; write(no) )",
        "( memberchk(c, [a, b|T]), T = [c|_] -> write(yes) ; write(no) )",
        "list_to_assoc([b-2, a-1, c-3], A), assoc_to_list(A, L), write(L)",
        "list_to_assoc([b-2, a-1], A), put_assoc(c, A, 3, A1), get_assoc(c, A1, V), write(V)",
        "list_to_assoc([a-1, b-2, c-3], A), del_assoc(b, A, V, A1), assoc_to_keys(A1, K), write(V-K)",
        "transpose_pairs([b-2, a-1], T), write(T)",
        "msort([b, a, c, a], L), write(L)",
        "aggregate_all(count, member(_, [a, b]), C), write(C)",
        "aggregate_all(sum(X), member(X, [1, 2, 3]), S), write(S)",
        "catch(must_be(integer, foo), error(E, _), true), write(E)",
        "catch(must_be(positive_integer, 0), error(E, _), true), write(E)",
        "catch(must_be(oneof([a, b]), c), error(E, _), true), write(E)",
        "( is_of_type(negative_integer, -2) -> write(yes) ; write(no) )",
        "char_type(a, to_upper(U)), write(U)",
        "code_type(53, digit(W)), write(W)",
        "format('~16r', [255])",
        "format('~2R', [5])",
        "between(1, inf, X), X > 3, !, write(X)",
        "succ(3, S), write(S)",
        "numbervars(f(X, Y, X), 0, E), write(f(X, Y, X)-E)",
        "findall(X, member(X, [a, b]), L, [z]), write(L)",
        "atom_to_term('foo(X, Y)', T, _), functor(T, N, A), write(N/A)",
        "( variant(f(X, Y), f(_, _)) -> write(yes) ; write(no) )",
        "current_output(S), write(a), tab(S, 2), write(b)",
        "nb_setval(k, f(1, a)), nb_getval(k, V), write(V)",
        "b_setval(k, 1), ( b_setval(k, 2), fail ; b_getval(k, V) ), write(V)",
        "nb_setval(k, base), ( b_setval(k, temp), fail ; true ), nb_getval(k, V), write(V)",
        "setup_call_cleanup(true, write(g), write(c)), write(k)",
        "( setup_call_cleanup(true, fail, write(c)) -> true ; write(f) )",
        "catch(setup_call_cleanup(true, throw(a), throw(b)), E, true), write(E)",
        "catch(setup_call_cleanup(true, true, throw(c)), E, true), write(E)",
        "findall(X, setup_call_cleanup(true, member(X, [1, 2]), write(c)), L), write(L)",
        "setup_call_cleanup(true, once(member(X, [1, 2])), write(c)), write(X)",
        "( setup_call_cleanup(fail, true, write(never)) -> true ; write(setup_failed) )",
        "T = f(a, b), setarg(1, T, x), write(T)",
        "T = f(a), ( setarg(1, T, x), fail ; true ), write(T)",
        "T = f(a), call((setarg(1, T, x), true)), write(T)",
        "T = counter(0), forall(member(_, [a, b, c]), ( arg(1, T, N), N1 is N + 1, nb_setarg(1, T, N1) )), arg(1, T, C), write(C)",
        "set_prolog_flag(occurs_check, true), ( X = f(X) -> write(cycled) ; write(failed) )",
        "set_prolog_flag(occurs_check, true), ( p(X, a) = p(f(X), a) -> write(cycled) ; write(failed) )",
        "set_prolog_flag(occurs_check, error), catch(X = f(X), error(_, _), write(caught))",
        "( ord_seteq([a, b], [a, b]) -> write(yes) ; write(no) )",
        "( ord_seteq([a, b], [a, c]) -> write(yes) ; write(no) )",
        "ord_symdiff([a, b, c], [b, d], D), write(D)",
        "aggregate_all(max(X, W), member(W-X, [a-1, b-3, c-2]), M), write(M)",
        "aggregate_all(min(X, W), member(W-X, [a-1, b-3, c-2]), M), write(M)",
        "nb_setval(diff_key, 42), ( nb_current(diff_key, V) -> write(V) ; write(unset) )",
        "( nb_current(diff_never_set, _) -> write(set) ; write(unset) )",
        "list_to_assoc([b-2, a-1, c-3], A), findall(K-V, gen_assoc(K, A, V), L), write(L)",
        "list_to_assoc([b-2, a-1], A), get_assoc(b, A, Old, A2, 9), assoc_to_list(A2, L), write(Old-L)",
        "list_to_assoc([b-2, a-1, c-3], A), del_min_assoc(A, K, V, A2), assoc_to_list(A2, L), write(K-V-L)",
        "list_to_assoc([b-2, a-1, c-3], A), del_max_assoc(A, K, V, A2), assoc_to_list(A2, L), write(K-V-L)",
        "( is_assoc(t) -> write(yes) ; write(no) ), ( is_assoc(foo) -> write(yes) ; write(no) )",
        "aggregate_all(r(sum(X), count), member(X, [1, 2, 3]), R), write(R)",
        "aggregate_all(p(max(X, W), count), member(W-X, [a-1, b-2]), R), write(R)",
        "aggregate_all(p(count, bag(X)), (member(X, [1]), fail), R), write(R)",
        "catch(aggregate_all(k(sum(_), foo), true, _), error(E, _), write(E))",
        "format(\"a~@b\", [write(mid)])",
        "( format(\"x~@\", [fail]) -> write(yes) ; write(no) )",
        "format(\"~W\", [f('A b'), [quoted(true)]])",
        "findall(C, char_type(C, digit(3)), L), write(L)",
        "findall(C, char_type(C, upper(a)), L), write(L)",
        "aggregate_all(count, char_type(_, digit(_)), N), write(N)",
        "with_output_to(atom(A), portray_clause((foo(V, W) :- bar(V), baz(W)))), write(A)",
        "with_output_to(atom(A), portray_clause((p :- (a -> b ; c)))), write(A)",
        "with_output_to(atom(A), portray_clause((p :- q, (a, b ; c)))), write(A)",
        "with_output_to(atom(A), portray_clause(f('A b', [1, 2]))), write(A)",
        "atom_string(ab, S), ( string(S) -> write(yes) ; write(no) ), writeq(S)",
        "atom_string(b, S), msort([f(x), a, S, 1], L), writeq(L)",
        "atom_string(ab, S), ( S == ab -> write(eq) ; write(neq) ), ( atom(S) -> write(a) ; write(na) ), ( atomic(S) -> write(t) ; write(nt) )",
        "string_concat(ab, cd, R), writeq(R)",
        "atom_string(abcd, W), string_concat(ab, B, W), writeq(B)",
        "atom_string(ab, W), findall(A-B, string_concat(A, B, W), L), writeq(L)",
        "catch(string_concat(ab, _, _), error(E, _), true), writeq(E)",
        "atom_chars(abc, L), string_length(L, N), write(N)",
        "atom_codes(abc, L), string_length(L, N), write(N)",
        "catch(string_length([a|_], _), error(E, _), true), writeq(E)",
        "catch(string_length([a, 98], _), error(E, _), true), writeq(E)",
        "catch(string_length([97, b], _), error(E, _), true), writeq(E)",
        "catch(string_length([foo], _), error(E, _), true), writeq(E)",
        "atom_chars('a,b', L), split_string(L, ',', '', P), writeq(P)",
        "atom_codes(abc, L), string_code(2, L, C), write(C)",
        "catch(string_code(-1, abc, _), error(E, _), true), writeq(E)",
        "atom_chars('42', L), number_string(N, L), write(N)",
        "atom_chars(' 42', L), ( number_string(_, L) -> write(yes) ; write(no) )",
        "atom_chars(abc, L), ( atom_string(abc, L) -> write(yes) ; write(no) )",
        "atom_chars(xy, L), text_to_string(L, S), writeq(S)",
        "( string_upper(abc, 'ABC') -> write(yes) ; write(no) )",
        "catch(string_upper(abc, f(x)), error(E, _), true), writeq(E)",
        "atom_string(ab, S), upcase_atom(S, U), writeq(U)",
        "atom_string(ab, S), atomic_list_concat([S, c], R), writeq(R)",
        "catch(atomic_list_concat([[a], b], _), error(E, _), true), writeq(E)",
        "catch(sub_string([a], 0, 1, _, _), error(E, _), true), writeq(E)",
        "atom_chars('f(a)', L), term_to_atom(T, L), writeq(T)",
        "term_to_atom([a, b], A), writeq(A)",
        "term_to_atom(1+2, A), writeq(A)",
        @"atom_codes('\n\'', Codes), write(Codes)",
        "X = - '->'(a,b), X == -('->'(a,b)), write(ok)",
        @"catch((read_term_from_atom('X = \\+ ;(a,b)', _, []),write(accepted)),error(syntax_error(_),_),write(rejected))",
        "atom_codes('g(1)', L), read_term_from_atom(L, T, []), writeq(T)",
        "with_output_to(codes(C, [0'!]), write(hi)), atom_codes(A, C), writeq(A)",
        "with_output_to(chars(C, [!]), write(hi)), atom_chars(A, C), writeq(A)",
        "catch(with_output_to(foo(x), true), error(E, _), true), writeq(E)",
        "catch(with_output_to(_, true), error(E, _), true), writeq(E)",
        "catch(format(42, '~w', [x]), error(E, _), true), writeq(E)",
        AtomFormatTypeError,
        "atom_chars(abc, L), format(atom(A), '~s', [L]), writeq(A)",
        "atom_string(ab, S), format(atom(A), '~a', [S]), writeq(A)",
        "catch(must_be(text, [a|_]), error(E, _), true), writeq(E)",
        "char_code(E, 128512), atom_concat(a, E, X), atom_concat(X, b, T), atom_length(T, N), write(N)",
        "char_code(E, 128512), atom_concat(a, E, X), atom_codes(X, L), write(L)",
        "char_code(E, 128512), atom_concat(a, E, X), atom_concat(X, b, T), findall(B-L, sub_atom(T, B, L, _, _), All), length(All, N), write(N)",
        "char_code(E, 128512), atom_concat(a, E, X), atom_concat(X, b, T), sub_atom(T, B, 1, 0, b), write(B)",
        "char_code(E, 128512), atom_concat(a, E, X), findall(P, atom_concat(P, _, X), All), length(All, N), write(N)",
        "char_code(D, 66600), upcase_atom(D, U), atom_codes(U, L), write(L)",
        "char_code(E, 128512), atom_concat('0\\'', E, T), atom_number(T, N), write(N)",
        "char_code(E, 128512), atom_string(E, S), string_length(S, N), write(N)",
        "char_code(E, 128512), atom_concat(a, E, X), atom_concat(X, b, T), string_code(2, T, C), write(C)",
        "char_code(E, 128512), atom_concat(a, E, X), atom_concat(X, b, T), split_string(T, E, '', P), length(P, N), write(N)",
        "char_code(E, 128512), atom_concat(a, E, X), atom_concat(X, b, T), sub_string(T, 1, 1, A, S), string_code(1, S, C), write(A-C)",
        "char_code(D, 66560), ( char_type(D, upper(L)) -> char_code(L, C), write(C) ; write(none) )",
        "atom_codes(A, [128512, 97]), atom_chars(A, Cs), length(Cs, N), write(N)",
        "X = 0'😀, write(X)",
        "atom_codes('\\x1F600\\', L), write(L)",
        "atom_codes('\\U0001F600\\u00e9', L), write(L)",
        "X = 'a😀b', atom_length(X, N), write(N)",
        "X = 𝑎bc, atom_length(X, N), write(N)",
        "writeq(f('𝑎bc', 'a😀b', 𐐨x))",
        "term_to_atom(T, 'g(𝑎bc)'), T = g(A), atom_length(A, N), write(N)",
        "format(atom(A), '~c~c', [128512, 97]), atom_codes(A, L), write(L)",
        "catch(format(atom(_), '~c', [-1]), error(E, _), true), write(E)",
        "char_code(E, 128512), with_output_to(codes(C), (put_char(E), put_code(97))), write(C)",
        "msort(['\\x1F600\\', '\\xFFFD\\', a, '\\xE000\\'], L), maplist(char_code, L, C), write(C)",
        "char_code(E, 128512), char_code(R, 65533), atom_string(E, SE), atom_string(R, SR), compare(O, SE, SR), write(O)",
        "char_code(E, 128512), char_code(R, 57344), atom_concat(a, E, X), atom_concat(a, R, Y), T =.. [X, 1], U =.. [Y, 1], compare(O, T, U), write(O)",
        "char_code(E, 128512), char_code(R, 65533), setof(X, member(X, [E, R, E]), L), maplist(char_code, L, C), write(C)",
        "X = f(😀), arg(1, X, A), atom_codes(A, C), write(C)",
        "writeq('中文')",
        "findall(T, (member(T, [graph, print, punct, cntrl]), code_type(0x378, T)), L), write(L)",
        UnicodeFormatCharacter,
        "findall(C, (between(9, 14, C), code_type(C, end_of_line)), L), write(L)",
        "( number_chars(1.0e9, ['1', '.', '0', 'E', '9']) -> write(yes) ; write(no) )",
        "catch((L = ['1'|L], number_chars(_, L)), error(type_error(list, C), _), true), nonvar(C), C = ['1'|T], C == T, write(caught)",
        "catch((L = [49|L], number_codes(1, L)), error(type_error(list, C), _), true), nonvar(C), C = [49|T], C == T, write(caught)",
        "catch((X = f(X), throw(X)), C, true), nonvar(C), C = f(T), C == T, write(caught)",
        "number_chars(N, [' ', '0', '\\'', a]), write(N)",
        "catch(number_codes(_, [48,39,92,48]), error(syntax_error(_), _), Caught = yes), Caught == yes, write(caught)",
        "number_codes(N, [48,39,39,39]), write(N)",
        "( length([_|L], 0) -> write(yes) ; write(no) )",
        "freeze(X, write(a)), X = 1, write(b)",
        "freeze(X, write(a)), X = Y, write(b), Y = 1",
        "freeze(X, write(w)), X = 1, ( write(a), fail ; write(b) )",
        "( freeze(X, fail), X = 1 -> write(yes) ; write(no) )",
        "findall(Z, (freeze(X, member(Z, [a, b])), X = go), L), write(L)",
        "freeze(X, write(x)), freeze(Y, write(y)), X = Y, X = 1",
        "catch((freeze(X, throw(bad)), X = 1), bad, write(caught))",
        "freeze(X, (Y = 1)), freeze(Y, write(y)), X = 0, write(end)",
        "frozen(_, G), write(G)",
        "nth0(1, [a, b, c], E, R), write(E-R)",
        "findall(N-E-R, nth1(N, [a, b], E, R), L), write(L)",
        "call_nth(member(X, [a, b, c]), 2), write(X)",
        "findall(N, call_nth(member(_, [a, b, c]), N), L), write(L)",
        "catch(call_nth(true, foo), error(E, _), true), write(E)",
        "catch(succ(-1, _), error(E, _), true), write(E)",
        "catch(succ(_, -1), error(E, _), true), write(E)",
        "catch(nth0(foo, [a], _), error(E, _), true), write(E)",
        "catch(length(L, -1), error(E, _), true), write(E)",
        "catch(length(a, -1), error(E, _), true), write(E)",
        "catch(length(L, 1.0), error(E, _), true), write(E)",
        "catch(length([], 0+0), error(E, _), true), write(E)",
        "string_to_atom(S, foo), writeq(S), string_to_atom(baz, B), writeq(B)",
        "string_chars(S, [a, b]), writeq(S), string_codes(S2, [99, 100]), writeq(S2)",
        "atom_string('42', T), number_string(N, T), writeq(N), number_string(2.5, S), writeq(S)",
        "atom_string(abc, T), ( number_string(_, T) -> write(yes) ; write(no) )",
        "split_string('a,b,,c', ',', '', L), writeq(L)",
        "split_string('/a//b/', '/', '/', L), writeq(L)",
        "split_string('  hi  ', '', ' ', L), writeq(L)",
        "sub_string(abcde, 1, 3, A, S), writeq(S-A)",
        "aggregate_all(count, sub_string(abc, _, _, _, _), N), writeq(N)",
        "string_code(2, abc, C), writeq(C)",
        "string_lower('AbC', L), string_upper('AbC', U), writeq(L), writeq(U)",
        "string_length(foo, N), writeq(N)",
        "with_output_to(string(S), write(hello)), writeq(S)",
        "format(string(S), '~w', [42]), writeq(S)",
        "atom_string(hi, S), format('~s', [S])",
        "atom_string(ab, S), writeq(S), nl, write(S)",
        "catch(must_be(string, foo), error(E, _), true), writeq(E)",
        // print_message/2 writes to user_error; the leading catch drops SWI's thread
        // decoration (the flag does not exist here, and the catch swallows that error).
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(type_error(atom, 1), context(foo/2, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(type_error(atom, []), context(foo/2, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(type_error(atom, f(x)), context(foo/2, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(instantiation_error, context(foo/2, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(domain_error(order, x), context(compare/3, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(existence_error(procedure, foo/2), context(bar/1, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(existence_error(stream, mystream), context(close/1, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(permission_error(input, stream, user_output), context(get_char/2, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(representation_error(max_arity), context(f/1, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(resource_error(memory), context(f/1, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(syntax_error(operator_expected), context(read/1, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(uninstantiation_error(bound), context(open/4, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(weird_error(a, b), context(f/1, _)))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(type_error(atom, 1), context(foo/2, 'extra note')))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(warning, format('hello ~w', [world]))",
        "catch(set_prolog_flag(message_context, []), _, true), catch(set_prolog_flag(verbose, normal), _, true), print_message(informational, format('fyi ~w', [3]))",
        "catch(set_prolog_flag(message_context, []), _, true), print_message(error, hello_world(42))",
        "print_message(silent, format('never', [])), write(done)",
        // Unbounded integers: promotion, demotion, literals, and helpers agree with GMP.
        "X is 2 ^ 100, write(X)",
        "X is 10 ^ 30 + 10 ^ 30, write(X)",
        "X is 999999999999 * 999999999999, write(X)",
        "X is -(10 ^ 30) mod 7, write(X)",
        "X is (10 ^ 30) // 999, write(X)",
        "X is (10 ^ 40) >> 100, write(X)",
        "X is 1 << 100, write(X)",
        "X is 2 ^ 100 - 2 ^ 100 + 7, write(X)",
        "X is truncate(1.0e25), write(X)",
        "X is min(10 ^ 30, 5), Y is max(10 ^ 30, 5), write(X-Y)",
        "X = 123456789012345678901234567890, Y = 123456789012345678901234567890, ( X == Y -> write(eq) ; write(ne) )",
        "atom_number('123456789012345678901234567890', X), Y is X + 1, write(Y)",
        "number_codes(X, [57, 57, 57, 57, 57, 57, 57, 57, 57, 57, 57, 57, 57, 57, 57, 57, 57, 57, 57, 57]), write(X)",
        // No floats beside integers: value-ordering numbers across kinds is SWI's documented
        // ISO deviation, which DotProlog deliberately does not follow.
        "msort([100000000000000000000000000000, 1, foo, 99999999999999999999999999999], L), write(L)",
        "( integer(123456789012345678901234567890) -> write(yes) ; write(no) )",
        "format('~d', [123456789012345678901234567890])",
        "format('~16r', [123456789012345678901234567890])",
        "succ(99999999999999999999999999, X), write(X)",
        "between(99999999999999999999999999, inf, X), !, write(X)",
        "current_prolog_flag(bounded, B), write(B)",
        "( current_prolog_flag(max_integer, _) -> write(max) ; write(no_max) )",
        "( current_prolog_flag(min_integer, _) -> write(min) ; write(no_min) )",
        "X is 10 ^ 21, writeq(X), nl, write(X)",
        // Rationals: exact arithmetic, canonical demotion, and the 1r3 spelling agree with GMP.
        "X is 1 rdiv 3, write(X)",
        "X is 2 rdiv 4, Y is 4 rdiv 2, write(X-Y)",
        "X is 1r3 + 1r6, write(X)",
        "X is 1r3 + 1, write(X)",
        "X is 1r3 * 3, write(X)",
        "X is 1r3 / 2, write(X)",
        "X is 1r2 + 0.5, write(X)",
        "X is 1r2 ^ 2, Y is 1r2 ^ (-2), write(X-Y)",
        "X is floor(7r2), Y is ceiling(7r2), Z is truncate(-7r2), write(X-Y-Z)",
        "X is numerator(6r4), Y is denominator(6r4), write(X-Y)",
        "X is rational(0.5), write(X)",
        "X is rationalize(0.1), write(X)",
        "X is (10 ^ 30) rdiv (2 ^ 100), write(X)",
        "X is min(1r3, 0), Y is max(1r3, 0), write(X-Y)",
        "( rational(1r3), rational(5), \\+ rational(0.5), \\+ integer(1r3) -> write(yes) ; write(no) )",
        "X = 22r7, writeq(X), nl, write(X)",
        "catch(X is 0.5 rdiv 2, error(E, _), true), write(E)"
    );

    // These goals agreed with SWI 10.0.2. List subsequent changes in release order
    // using SWI's numeric version flag (major * 10000 + minor * 100 + patch).
    private sealed record VersionedOutput(string Modern, params (int Since, string Output)[] Changes)
    {
        public string ForSwi(int version)
        {
            var result = Modern;
            foreach (var (since, output) in Changes)
            {
                if (version < since)
                    break;
                result = output;
            }
            return result;
        }
    }

    private static readonly Dictionary<string, VersionedOutput> Versioned = new(StringComparer.Ordinal)
    {
        ["char_code(E, 128512), format(atom(A), '~w~t~6|x', [E]), atom_length(A, N), write(N)"] = new("7", (10_01_06, "6")),
        ["char_code(E, 128512), format(atom(A), '~a~t~4+~a', [E, z]), atom_length(A, N), write(N)"] = new("5", (10_01_06, "4")),
        ["writeq(- '😀')"] = new("- 😀", (10_01_07, "-'😀'"), (10_01_08, "-😀")),
        ["X = [€, ∀], writeq(X)"] = new("[€,∀]", (10_01_07, "['€','∀']"), (10_01_08, "[€,∀]")),
        ["atom_codes(A, [0'x, 0x301]), writeq(A)"] = new("x\u0301", (10_01_07, "'x\u0301'")),
        ["atom_codes(A, [0'a, 0x2028, 0'b]), writeq(A)"] = new(
            "'a\\x2028\\b'",
            (10_01_07, "'a\u2028b'"),
            (11_00_03, "'a\\x2028\\b'")
        ),
        ["catch(code_type(1114112, _), error(E, _), true), write(E)"] = new(
            "domain_error(character,1114112)",
            (10_01_08, "type_error(character_code,1114112)")
        ),
        ["catch(format(atom(_), '~c', [1114112]), error(E, _), true), write(E)"] = new(
            "representation_error(code_point)",
            (10_01_08, "format_argument_type(c,1114112)")
        ),
        ["catch(string_concat([a, b], [c], _), error(E, _), true), writeq(E)"] = new(
            "type_error(atomic,[a,b])",
            (10_01_11, "type_error(string,[a,b])")
        ),
        ["catch(string_concat(_, f(x), ab), error(E, _), true), writeq(E)"] = new(
            "type_error(atomic,f(x))",
            (10_01_11, "type_error(string,f(x))")
        ),
        ["catch(string_length(f(x), _), error(E, _), true), writeq(E)"] = new(
            "type_error(text,f(x))",
            (10_01_11, "type_error(string,f(x))")
        ),
        ["catch(split_string(42, ',', '', _), error(E, _), true), writeq(E)"] = new(
            "type_error(text,42)",
            (10_01_11, "type_error(string,42)")
        ),
        ["catch(number_string(_, abc), error(E, _), true), writeq(E)"] = new(
            "type_error(list,abc)",
            (10_01_11, "type_error(string,abc)")
        ),
        ["catch(read_term_from_atom(42, _, []), error(E, _), true), writeq(E)"] = new(
            "type_error(text,42)",
            (10_01_11, "type_error(string,42)")
        ),
        [
            "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(type_error(evaluable, foo/0), context((is)/2, _)))"
        ] = new(
            "ERROR: is/2: Arithmetic: `foo/0' is not a function",
            (10_01_14, "ERROR: (is)/2: Arithmetic: `foo/0' is not a function")
        ),
        [
            "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(permission_error(modify, static_procedure, foo/2), context(assertz/1, _)))"
        ] = new(
            "ERROR: assertz/1: No permission to modify static procedure `foo/2'",
            (10_01_14, "ERROR: assertz/1: No permission to modify static procedure foo/2")
        ),
        [
            "catch(set_prolog_flag(message_context, []), _, true), print_message(error, error(evaluation_error(zero_divisor), context((is)/2, _)))"
        ] = new(
            "ERROR: is/2: Arithmetic: evaluation error: `zero_divisor'",
            (10_01_14, "ERROR: (is)/2: Arithmetic: evaluation error: `zero_divisor'")
        ),
    };

    public static readonly TheoryData<string> VersionedGoals = new(Versioned.Keys);

    // Every goal stays runnable on DotProlog alone.
    [Theory]
    [MemberData(nameof(Corpus))]
    public void CorpusGoalsRunOnDotProlog(string goal) => Assert.NotEqual(string.Empty, RunDotProlog(goal));

    [Fact]
    public void ModernSortsIntegersBeforeRationals() => Assert.Equal("[1,2,1r2,3r2,foo]", RunDotProlog(RationalSort).Trim());

    [Fact]
    public async Task SwiSortsIntegersAndRationalsByValue() => Assert.Equal("[1r2,1,3r2,2,foo]", await RunSwi(RationalSort));

    [Theory]
    [MemberData(nameof(VersionedGoals))]
    public void ModernOutputIsIndependentOfSwiVersion(string goal) =>
        Assert.Equal(Versioned[goal].Modern, RunDotProlog(goal).Trim());

    [Theory]
    [MemberData(nameof(VersionedGoals))]
    public async Task CheckVersionedSwiOutput(string goal)
    {
        var version = await SwiVersion.Value;
        var expected = Versioned[goal];
        Assert.Equal(expected.Modern, RunDotProlog(goal).Trim());
        Assert.Equal(expected.ForSwi(version), await RunSwi(goal));
    }

    [Theory]
    [MemberData(nameof(Corpus))]
    public async Task DotPrologAgreesWithSwiProlog(string goal)
    {
        if (goal == AtomFormatTypeError)
            Assert.SkipWhen(await SwiVersion.Value < 10_00_00, "This comparison requires SWI-Prolog 10.0 or later.");
        if (goal == UnicodeFormatCharacter)
            Assert.SkipWhen(await SwiVersion.Value < 10_01_00, "This comparison requires SWI-Prolog 10.1 or later.");

        Assert.Equal(await RunSwi(goal), RunDotProlog(goal).Trim());
    }

    private static readonly Lazy<Task<int>> SwiVersion = new(async () =>
    {
        var text = await RunSwi("current_prolog_flag(version, V), write(V)");
        Assert.True(
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var version) && version > 0,
            $"Unexpected SWI-Prolog version: {text}"
        );
        return version;
    });

    private static async Task<string> RunSwi(string goal)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(OptInVariable) == "1",
            $"Set {OptInVariable}=1 to run the SWI differential suite."
        );
        var swipl = FindSwipl();
        Assert.SkipWhen(swipl is null, "swipl was not found on PATH.");

        // -f none keeps a user's init file from changing flags or loading libraries.
        // Flush before shutdown: SWI 9.2.9 can intermittently exit with status zero
        // without delivering buffered output (reproduced with the empty aggregate case).
        (var exitCode, var log) = await ChildProcess.RunAsync(
            swipl!,
            ["-f", "none", "-q", "-g", goal, "-g", "flush_output(user_output), flush_output(user_error)", "-t", "halt"],
            Path.GetTempPath()
        );

        Assert.True(exitCode == 0, $"swipl failed on {goal}: {log}");
        return log.Trim();
    }

    private static string RunDotProlog(string goal)
    {
        // One writer for both streams, because the swipl side of the comparison is also
        // stdout and stderr concatenated. A corpus goal therefore writes to one stream only.
        var output = new StringWriter();
        using var engine = new PrologEngine { Output = output, Error = output };

        var loaded = engine.ConsultText($":- initialization(({goal})).", "differential.pl");
        Assert.True(loaded.Success, string.Join("; ", loaded.Diagnostics));
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        return output.ToString();
    }

    private static string? FindSwipl()
    {
        var name = OperatingSystem.IsWindows() ? "swipl.exe" : "swipl";
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (directory.Length == 0)
            {
                continue;
            }

            var candidate = Path.Combine(directory, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
