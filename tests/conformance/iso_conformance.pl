% Conformance cases derived from ISO/IEC 13211-1:1995, clause 8 (built-in predicates).
%
% Each case gives a reference, a goal, and what the standard says that goal does.
% A reference with a /scenario suffix is a unique case ID in evidence.tsv.
% Older, repeated references are group labels only.
%
%   success            the goal succeeds
%   failure            the goal fails
%   error(Formal)      the goal raises error(Formal, _)
%
% This is our own encoding of the standard, not a third-party suite. It is written as ordinary
% Prolog so it can be run against another system for comparison.
%
% Every case is run through call/1, so a case involving cut measures the meta-call path rather
% than what the same goal would do written directly in a clause body. The two differ here, and
% COMPATIBILITY.md says how.


% --- Helpers used by the cases below -----------------------------------------
% The harness uses only standard predicates. Temporary streams replace the
% implementation-specific atom-capture helpers so the same corpus runs in StrictIso.

reads_as(Text, Term) :- read_atom(Text, Read, []), Read == Term.

read_atom(Text, Term, Options) :-
    open('iso_conformance_input.tmp', write, Output),
    write(Output, Text),
    write(Output, '.\n'),
    close(Output),
    open('iso_conformance_input.tmp', read, Input),
    catch(read_term(Input, Read, Options), Ball, (close(Input), throw(Ball))),
    close(Input),
    Term = Read.

writeq_gives(Term, Expected) :- captured_atom(writeq(Term), Written), Written == Expected.

write_gives(Term, Expected) :- captured_atom(write(Term), Written), Written == Expected.

writeq_codes(Term, Expected) :- captured_codes(writeq(Term), Written), Written == Expected.

captured_atom(Goal, Atom) :-
    captured_codes(Goal, Codes),
    atom_codes(Atom, Codes).

captured_codes(Goal, Codes) :-
    current_output(Previous),
    open('iso_conformance_output.tmp', write, Capture),
    set_output(Capture),
    catch(call(Goal), Ball, (set_output(Previous), close(Capture), throw(Ball))),
    set_output(Previous),
    close(Capture),
    open('iso_conformance_output.tmp', read, Input),
    read_codes(Input, Codes),
    close(Input).

read_codes(Input, Codes) :-
    get_code(Input, Code),
    (   Code == -1
    ->  Codes = []
    ;   Codes = [Code|Rest],
        read_codes(Input, Rest)
    ).

iso_member(X, [X|_]).
iso_member(X, [_|Xs]) :- iso_member(X, Xs).

iso_length(List, Length) :- iso_length_remaining(List, Length, 0).
iso_length_remaining([], Remaining, Remaining).
iso_length_remaining([_|Rest], Remaining, Length) :-
    Remaining > 0,
    Next is Remaining - 1,
    iso_length_remaining(Rest, Next, Length).

repeated_arguments(1, a).
repeated_arguments(N, Arguments) :-
    N > 1,
    Next is N - 1,
    repeated_arguments(Next, Rest),
    atom_concat('a,', Rest, Arguments).

compound_source(Arity, Source) :-
    repeated_arguments(Arity, Arguments),
    atom_concat('f(', Arguments, Prefix),
    atom_concat(Prefix, ')', Source).

% --- 8.2 Unification ---------------------------------------------------------
iso_case('8.2.1/bind', (_X = 1), success).
iso_case('8.2.1', (1 = 2), failure).
iso_case('8.2.1/compound', (f(X1, b) = f(a, Y1)), success).
iso_case('8.2.1/clash', (f(a) = g(a)), failure).
iso_case('8.2.2/cycle', unify_with_occurs_check(X2, f(X2)), failure).
iso_case('8.2.2/binding', (unify_with_occurs_check(X3, f(a)), X3 == f(a)), success).
iso_case('8.2.2', (unify_with_occurs_check(X4, Y4), X4 == Y4), success).
iso_case('8.2.2/rollback', (\+ unify_with_occurs_check(f(X5, X5), f(a, b)), var(X5)), success).
iso_case('8.2.3', \+ (_X \= _Y), success).
iso_case('8.2.3', (1 \= 2), success).
iso_case('8.2.4', subsumes_term(a, a), success).
iso_case('8.2.4', subsumes_term(f(_X, _Y), f(Z6, Z6)), success).
iso_case('8.2.4', subsumes_term(f(Z7, Z7), f(_X, _Y)), failure).
iso_case('8.2.4', subsumes_term(g(X6), g(f(X6))), failure).
iso_case('8.2.4', subsumes_term(X7, f(X7)), failure).
iso_case('8.2.4', (subsumes_term(X8, Y8), subsumes_term(Y8, f(X8))), success).

% --- 8.3 Type testing --------------------------------------------------------
iso_case('8.3.1/free', var(_), success).
iso_case('8.3.1/atom', var(foo), failure).
iso_case('8.3.2/atom', atom(atom), success).
iso_case('8.3.2/nil', atom([]), success).
iso_case('8.3.2/integer', atom(1), failure).
iso_case('8.3.2/compound', atom(f(a)), failure).
iso_case('8.3.3/integer', integer(3), success).
iso_case('8.3.3/float', integer(3.3), failure).
iso_case('8.3.4/float', float(3.3), success).
iso_case('8.3.4/integer', float(3), failure).
iso_case('8.3.5/atom', atomic(atom), success).
iso_case('8.3.5/integer', atomic(1), success).
iso_case('8.3.5/compound', atomic(f(a)), failure).
iso_case('8.3.5/free', atomic(_), failure).
iso_case('8.3.6/structure', compound(f(a)), success).
iso_case('8.3.6/list', compound([a]), success).
iso_case('8.3.6/atom', compound(a), failure).
iso_case('8.3.7/float', nonvar(33.3), success).
iso_case('8.3.7/free', nonvar(_), failure).
iso_case('8.3.8/integer', number(3), success).
iso_case('8.3.8/float', number(3.3), success).
iso_case('8.3.8/atom', number(a), failure).
iso_case('8.3.9/atom', callable(a), success).
iso_case('8.3.9/compound', callable(f(a)), success).
iso_case('8.3.9/integer', callable(1), failure).
iso_case('8.3.9/conjunction', callable((1, 2)), success).
iso_case('8.3.10/integer', ground(3), success).
iso_case('8.3.10/nested_variable', ground(a(1, _)), failure).
iso_case('8.3.11/nested_variable', acyclic_term(a(1, _)), success).

% --- 8.4 Term comparison -----------------------------------------------------
iso_case('8.4.1/identical', (1 == 1), success).
iso_case('8.4.1/not_distinct', (1 \== 1), failure).
iso_case('8.4.1/atoms', (aardvark @< zebra), success).
iso_case('8.4.1', (short @< short), failure).
iso_case('8.4.1/arity', (foo(a, b) @< north(a)), failure).
iso_case('8.4.1/numeric_types', (1.0 @< 1), success).
% 7.2.1: every float precedes every integer, regardless of value. The pinned
% independent corpus (predicates/sort_2/tests.lgt, iso_sort_2_02) encodes the
% same reading; ordering numbers by value is SWI-Prolog's documented deviation.
iso_case('8.4.1', (1 @< 2.5), failure).
iso_case('8.4.1', (2.5 @< 3), success).
iso_case('8.4.1', (2.5 @< 2), success).
iso_case('8.4.2', compare(<, 1, 2), success).
iso_case('8.4.2', compare(>, 1, 2.5), success).
iso_case('8.4.2', compare(=, 1, 1), success).
iso_case('8.4.2', compare(>, 2, 1), success).
iso_case('8.4.2', compare(1, a, b), error(type_error(atom, 1))).
iso_case('8.4.2/bad_order', compare(foo, a, b), error(domain_error(order, foo))).
iso_case('8.4.3', sort([b, a, b], [a, b]), success).
iso_case('8.4.3', sort([], []), success).
iso_case('8.4.3', sort([1, 1], [1, 1]), failure).
iso_case('8.4.3', sort([1 | _], _), error(instantiation_error)).
iso_case('8.4.3', sort(atom, _), error(type_error(list, atom))).
iso_case('8.4.3', sort([], atom), error(type_error(list, atom))).
iso_case('8.4.4', keysort([b-1, a-2], [a-2, b-1]), success).
iso_case('8.4.4', keysort([a-1, a-2], [a-1, a-2]), success).
iso_case('8.4.4', keysort([_], _), error(instantiation_error)).
iso_case('8.4.4/bad_pair', keysort([not_a_pair], _), error(type_error(pair, not_a_pair))).

% --- 8.5 Term creation and decomposition -------------------------------------
iso_case('8.5.1/compound', functor(foo(a, b, c), foo, 3), success).
iso_case('8.5.1/atom', functor(foo, foo, 0), success).
iso_case('8.5.1', functor([_|_], '.', 2), success).
iso_case('8.5.1', functor(1, 1, 0), success).
iso_case('8.5.1', functor(_, _, _), error(instantiation_error)).
iso_case('8.5.1', functor(_, foo, _), error(instantiation_error)).
iso_case('8.5.1', functor(_, foo, a), error(type_error(integer, a))).
iso_case('8.5.1', functor(_, _, 1), error(instantiation_error)).
iso_case('8.5.1', functor(_, foo(a), 1), error(type_error(atomic, foo(a)))).
iso_case('8.5.1', functor(_, foo(a), 0), error(type_error(atomic, foo(a)))).
iso_case('8.5.1', functor(_, 1, 1), error(type_error(atom, 1))).
iso_case('8.5.1', functor(_, f, -1), error(domain_error(not_less_than_zero, -1))).
iso_case('8.5.1', functor(_, f, 255), success).
iso_case('8.5.1/max_arity', functor(_, f, 256), error(representation_error(max_arity))).
iso_case('8.5.2/first', arg(1, foo(a, b), a), success).
iso_case('8.5.2/out_of_range', arg(3, foo(a, b), _), failure).
iso_case('8.5.2', arg(0, foo(a, b), _), failure).
iso_case('8.5.2', arg(_, foo(a), _), error(instantiation_error)).
iso_case('8.5.2', arg(1, _, _), error(instantiation_error)).
iso_case('8.5.2', arg(a, foo(a), _), error(type_error(integer, a))).
iso_case('8.5.2', arg(1, atom, _), error(type_error(compound, atom))).
iso_case('8.5.2', arg(-1, foo(a), _), error(domain_error(not_less_than_zero, -1))).
iso_case('8.5.3/compound', (foo(a, b) =.. [foo, a, b]), success).
iso_case('8.5.3', (foo =.. [foo]), success).
iso_case('8.5.3', (1 =.. [1]), success).
iso_case('8.5.3/list', ([a] =.. ['.', a, []]), success).
iso_case('8.5.3', (_ =.. _), error(instantiation_error)).
iso_case('8.5.3', (_ =.. [foo, a | _]), error(instantiation_error)).
iso_case('8.5.3', (_ =.. [_, a]), error(instantiation_error)).
iso_case('8.5.3', (_ =.. [foo(a), a]), error(type_error(atom, foo(a)))).
iso_case('8.5.3', (_ =.. [1, a]), error(type_error(atom, 1))).
iso_case('8.5.3', (_ =.. atom), error(type_error(list, atom))).
iso_case('8.5.3', (_ =.. [foo | tail]), error(type_error(list, [foo | tail]))).
iso_case('8.5.3', (_ =.. [_]), error(instantiation_error)).
iso_case('8.5.3', (_ =.. [foo(a)]), error(type_error(atomic, foo(a)))).
iso_case('8.5.3', (_ =.. []), error(domain_error(non_empty_list, []))).
iso_case('8.5.3', (iso_length(As1, 255), L1 = [f | As1], T1 =.. L1, functor(T1, f, 255)), success).
iso_case('8.5.3', (iso_length(As2, 256), _ =.. [f | As2]), error(representation_error(max_arity))).
iso_case('8.5.4', copy_term(_, _), success).
iso_case('8.5.4', copy_term(a, a), success).
iso_case('8.5.4', copy_term(a, b), failure).
iso_case('8.5.4', (copy_term(f(X2, X2), f(A2, B2)), A2 == B2), success).
iso_case('8.5.5', (term_variables(t, Vars1), Vars1 == []), success).
iso_case('8.5.5', (term_variables(A3+B3*C3/B3-D3, Vars2), Vars2 == [A3, B3, C3, D3]), success).
iso_case('8.5.5', term_variables(t, [_, _|a]), error(type_error(list, [_, _|a]))).
iso_case('8.5.5', (term_variables(A4+B4+B4, [B4|Vars3]), A4 == B4, Vars3 == [B4]), success).

% --- 8.6 Arithmetic evaluation -----------------------------------------------
iso_case('8.6.1/integer_add', (X3 is 3 + 11, X3 =:= 14), success).
iso_case('8.6.1/float_sub', (X4 is 3.5 - 0.5, X4 =:= 3.0), success).
iso_case('8.6.1/not_evaluable', (_ is foo), error(type_error(evaluable, foo/0))).
iso_case('8.6.1/unbound', (_ is _), error(instantiation_error)).
iso_case('8.6.1', (_ is 1 + a), error(type_error(evaluable, a/0))).
iso_case('8.6.1/integer_zero', (_ is 1 // 0), error(evaluation_error(zero_divisor))).
iso_case('8.6.1/divide_zero', (_ is 1 / 0), error(evaluation_error(zero_divisor))).
iso_case('8.6.1', (_ is 0 / 0), error(evaluation_error(zero_divisor))).
iso_case('8.6.1', (foo is 1 + 1), failure).
iso_case('8.6.1/float_quotient', (X10 is 6 / 3, float(X10), X10 =:= 2.0), success).
iso_case('8.6.1/float_zero', (_ is 1.0 / 0.0), error(evaluation_error(zero_divisor))).
iso_case('8.6.1/zero_over_zero', (_ is 0.0 / 0.0), error(evaluation_error(zero_divisor))).
iso_case('8.6.1/wrong_integer', (_ is 1 // 2.0), error(type_error(integer, 2.0))).
iso_case('8.6.1/power_float', (X11 is 2 ** 3, float(X11), X11 =:= 8.0), success).
iso_case('8.6.1', (_ is 2 ^ -1), error(type_error(float, 2))).
iso_case('8.6.1', (1 ^ (-1) =:= 1), success).
iso_case('8.6.1', ((-1) ^ (-2) =:= 1), success).
iso_case('8.6.1', (_ is 0 ^ -1), error(evaluation_error(undefined))).
iso_case('8.6.1/min', (X12 is min(1.0, 1), integer(X12)), success).
iso_case('8.6.1/max', (X13 is max(1.0, 1), integer(X13)), success).
iso_case('8.6.1/complement', (X14 is \ 1, X14 =:= -2), success).
iso_case('8.6.1', (_ is \ 1.0), error(type_error(integer, 1.0))).
iso_case('8.6.1/shift_left', (1 << 2 =:= 4), success).
iso_case('8.6.1/shift_right', (4 >> 2 =:= 1), success).
iso_case('8.6.1', (X is 1 << 60, X =:= 1152921504606846976), success).
iso_case('8.6.1', (_ is 1.0 << 2), error(type_error(integer, 1.0))).
iso_case('8.6.1/pi', (X15 is pi, X15 > 3.14, X15 < 3.15), success).
iso_case('8.6.1', (X16 is sqrt(9), float(X16), X16 =:= 3.0), success).
iso_case('8.6.1', (_ is sqrt(-1)), error(evaluation_error(undefined))).
iso_case('8.6.1/sin', (sin(0) =:= 0.0), success).
iso_case('8.6.1/cos', (cos(0) =:= 1.0), success).
iso_case('8.6.1', (tan(0) =:= 0.0), success).
iso_case('8.6.1', (asin(0) =:= 0.0), success).
iso_case('8.6.1', (acos(1) =:= 0.0), success).
iso_case('8.6.1/atan', (atan(0) =:= 0.0), success).
iso_case('8.6.1', (atan2(0, 1) =:= 0.0), success).
iso_case('8.6.1', (_ is atan2(0, 0)), error(evaluation_error(undefined))).
iso_case('8.6.1/exp', (exp(0) =:= 1.0), success).
iso_case('8.6.1/log', (log(1) =:= 0.0), success).
iso_case('8.6.1/log_zero', (_ is log(0)), error(evaluation_error(undefined))).
iso_case('8.6.1/float', (X17 is float(3), float(X17), X17 =:= 3.0), success).
iso_case('8.6.1/round_positive', (round(1.5) =:= 2), success).
iso_case('8.6.1/round_negative', (round(-1.5) =:= -1), success).
iso_case('8.6.1/truncate', (truncate(-1.9) =:= -1), success).
iso_case('8.6.1', (floor(-1.1) =:= -2), success).
iso_case('8.6.1/ceiling', (ceiling(-1.1) =:= -1), success).
iso_case('8.6.1/wrong_float', (_ is floor(1)), error(type_error(float, 1))).
iso_case('8.6.1', (float_integer_part(-1.25) =:= -1.0), success).
iso_case('8.6.1', (float_fractional_part(-1.25) =:= -0.25), success).
iso_case('8.6.1', (_ is float_integer_part(1)), error(type_error(float, 1))).
iso_case('8.6.1', (X is 2 ^ 59, X =:= 576460752303423488), success).
iso_case('9.1.1', (+3 =:= 3), success).
iso_case('9.1.1', ((-7 div 3) =:= -3), success).
iso_case('9.3.11', (_ is asin(2)), error(evaluation_error(undefined))).
iso_case('9.3.12', (_ is acos(1.5)), error(evaluation_error(undefined))).
iso_case('9.4.6', (xor(10, 12) =:= 6), success).
iso_case('9.4.6', (_ is xor(1.0, 2)), error(type_error(integer, 1.0))).

% --- 8.7 Arithmetic comparison -----------------------------------------------
iso_case('8.7.1/mixed_equal', (0 =:= 0.0), success).
iso_case('8.7.1/unequal', (1 =\= 2), success).
iso_case('8.7.1/less', (1 < 2), success).
iso_case('8.7.1/less_equal', (2 =< 2), success).
iso_case('8.7.1/greater', (3 > 2), success).
iso_case('8.7.1/greater_equal', (3 >= 3), success).
iso_case('8.7.1/unbound', (_ < 1), error(instantiation_error)).
iso_case('8.7.1/unevaluable', (a < 1), error(type_error(evaluable, a/0))).

% --- 8.8 Clause retrieval and information ------------------------------------
iso_case('8.8.1', clause(_, _), error(instantiation_error)).
iso_case('8.8.1', clause(_, b), error(instantiation_error)).
iso_case('8.8.1', clause(4, _), error(type_error(callable, 4))).
iso_case('8.8.1/private', clause(repeat_guard(_), _), error(permission_error(access, private_procedure, repeat_guard/1))).
iso_case('8.8.1', clause(write(_), _), error(permission_error(access, private_procedure, write/1))).
iso_case('8.8.1', clause(iso_absent(_), 4), error(type_error(callable, 4))).
iso_case('8.8.2/defined', current_predicate(repeat_guard/1), success).
iso_case('8.8.2/builtin', current_predicate(write/1), failure).
iso_case('8.8.2', (current_predicate(repeat_guard/A10), A10 == 1), success).
iso_case('8.8.2', (assertz(iso_empty(a)), retractall(iso_empty(_)), current_predicate(iso_empty/1), \+ iso_empty(_)), success).
iso_case('8.8.2', (assertz(iso_gone(a)), abolish(iso_gone/1), \+ current_predicate(iso_gone/1)), success).
iso_case('8.8.2/bad_indicator', current_predicate(4), error(type_error(predicate_indicator, 4))).
iso_case('8.8.2/bad_arity', current_predicate(foo/a), error(type_error(predicate_indicator, foo/a))).
iso_case('8.8.2/bad_name', current_predicate(4/1), error(type_error(predicate_indicator, 4/1))).
iso_case('8.8.2/negative_arity', current_predicate(foo/(-1)), error(type_error(predicate_indicator, foo/(-1)))).
iso_case('8.8.2/unknown_arity', current_predicate(foo/256), failure).

% --- 8.9 Clause creation and destruction -------------------------------------
iso_case('8.9.1', assertz(iso_scratch(1)), success).
iso_case('8.9.1', assertz(_), error(instantiation_error)).
iso_case('8.9.1', assertz(4), error(type_error(callable, 4))).
iso_case('8.9.2/bad_body', assertz((iso_scratch(_) :- 4)), error(type_error(callable, 4))).
iso_case('8.9.2', asserta(iso_scratch(0)), success).
iso_case('8.9.2', asserta(_), error(instantiation_error)).
iso_case('8.9.3', retract(_), error(instantiation_error)).
iso_case('8.9.3', retract(iso_absent(_)), failure).
iso_case('8.9.3', retract(repeat_guard(_)), error(permission_error(modify, static_procedure, repeat_guard/1))).
iso_case('8.9.5', (assertz(iso_retractall(a)), retractall(iso_retractall(_)), \+ iso_retractall(_)), success).
iso_case('8.9.5', retractall(iso_absent(_)), error(existence_error(procedure, iso_absent/1))).
iso_case('8.9.5', retractall(_), error(instantiation_error)).
iso_case('8.9.5', retractall(3), error(type_error(callable, 3))).
iso_case('8.9.5', retractall(repeat_guard(_)), error(permission_error(modify, static_procedure, repeat_guard/1))).

% --- 8.10 All solutions ------------------------------------------------------
iso_case('8.10.1', findall(X5, iso_member(X5, [1, 2]), [1, 2]), success).
iso_case('8.10.1', findall(_, fail, []), success).
iso_case('8.10.1', findall(_, _, _), error(instantiation_error)).
iso_case('8.10.1', findall(_, 4, _), error(type_error(callable, 4))).
iso_case('8.10.1', findall(_, true, atom), error(type_error(list, atom))).
iso_case('8.10.1', findall(_, fail, atom), error(type_error(list, atom))).
iso_case('8.10.1', findall(_, true, [a | tail]), error(type_error(list, [a | tail]))).
iso_case('8.10.1', (findall(X5a, iso_member(X5a, [a, b]), [a | T5a]), T5a == [b]), success).
iso_case('8.10.2', bagof(X6, iso_member(X6, [1, 2]), [1, 2]), success).
iso_case('8.10.2', bagof(_, fail, _), failure).
iso_case('8.10.2', bagof(_, _, _), error(instantiation_error)).
iso_case('8.10.2', bagof(_, 4, _), error(type_error(callable, 4))).
iso_case('8.10.2', bagof(_, true, atom), error(type_error(list, atom))).
iso_case('8.10.2', bagof(_, fail, atom), error(type_error(list, atom))).
iso_case('8.10.2', bagof(_, true, [a | tail]), error(type_error(list, [a | tail]))).
iso_case('8.10.2', (bagof(X6a, iso_member(X6a, [a, b]), [a | T6a]), T6a == [b]), success).
iso_case('8.10.3/sorted_unique', setof(X7, iso_member(X7, [2, 1, 2]), [1, 2]), success).
iso_case('8.10.3', setof(_, fail, _), failure).
iso_case('8.10.3', setof(_, _, _), error(instantiation_error)).
iso_case('8.10.3', setof(_, 4, _), error(type_error(callable, 4))).
iso_case('8.10.3', setof(_, true, atom), error(type_error(list, atom))).
iso_case('8.10.3', setof(_, fail, atom), error(type_error(list, atom))).
iso_case('8.10.3', setof(_, true, [a | tail]), error(type_error(list, [a | tail]))).
iso_case('8.10.3', (setof(X7a, iso_member(X7a, [b, a]), [a | T7a]), T7a == [b]), success).

% --- 8.11 Stream selection ---------------------------------------------------
iso_case('8.11.1', (current_output(S1), S1 == S1), success).
iso_case('8.11.2', (current_input(S2), S2 == S2), success).
iso_case('8.11.8/input', (current_input(S8), stream_property(S8, input)), success).
iso_case('8.11.8', stream_property(foo, input), error(domain_error(stream, foo))).
iso_case('8.11.9', stream_property(user_input, input), success).
iso_case('8.11.9', stream_property(user_input, mode(read)), success).
iso_case('8.11.9', stream_property(user_input, alias(user_input)), success).
iso_case('8.11.9', stream_property(user_input, type(text)), success).
iso_case('8.11.9', stream_property(user_input, reposition(false)), success).
iso_case('8.11.9', stream_property(user_input, eof_action(reset)), success).
iso_case('8.11.9', stream_property(user_output, output), success).
iso_case('8.11.9', stream_property(user_output, mode(append)), success).
iso_case('8.11.9', (\+ stream_property(S9, alias(S9)), var(S9)), success).
iso_case('8.11.9', stream_property(1, _), error(domain_error(stream, 1))).
iso_case('8.11.9', stream_property(no_such_alias, _), error(domain_error(stream, no_such_alias))).
iso_case('8.11.9', stream_property(_, nonsense), error(domain_error(stream_property, nonsense))).
iso_case('8.11.9', stream_property(_, mode(1)), error(domain_error(stream_property, mode(1)))).

% --- 8.14 Term input and output ----------------------------------------------
iso_case('8.14.2.5/write_canonical_list', write_canonical([1, 2, 3]), success).
iso_case('8.14.2', write_canonical('a b'), success).
iso_case('8.14.3', (op(30, xfy, iso_op), current_op(30, xfy, iso_op)), success).
iso_case('8.14.3', op(_, xfy, iso_bad), error(instantiation_error)).
iso_case('8.14.3', op(30, _, iso_bad), error(instantiation_error)).
iso_case('8.14.3', op(a, xfy, iso_bad), error(type_error(integer, a))).
iso_case('8.14.3', op(30, a, iso_bad), error(domain_error(operator_specifier, a))).
iso_case('8.14.3', op(1300, xfx, iso_bad), error(domain_error(operator_priority, 1300))).
iso_case('8.14.3', op(30, xfy, 0), error(type_error(list, 0))).
iso_case('8.14.3', op(30, xfx, ','), error(permission_error(modify, operator, ','))).
iso_case('8.14.3', op(500, xfy, {}), error(permission_error(create, operator, {}))).
iso_case('8.14.3', op(500, xfy, []), error(permission_error(create, operator, []))).
iso_case('8.14.3', op(1000, xfy, '|'), error(permission_error(create, operator, '|'))).
iso_case('8.14.3', op(1150, fx, '|'), error(permission_error(create, operator, '|'))).

% --- 8.15 Logic and control --------------------------------------------------
iso_case('8.15.1', \+ true, failure).
iso_case('8.15.1', \+ fail, success).
iso_case('8.15.1', \+ _, error(instantiation_error)).
iso_case('8.15.1', \+ 4, error(type_error(callable, 4))).
iso_case('8.15.2', once(!), success).
iso_case('8.15.2', once(fail), failure).
iso_case('8.15.2', once(_), error(instantiation_error)).
iso_case('8.15.2', once(4), error(type_error(callable, 4))).
iso_case('8.15.3/cut', (repeat, !), success).
iso_case(
    '8.15.3',
    (
        assertz(iso_repeat_count(0)),
        repeat,
        retract(iso_repeat_count(N10)),
        N11 is N10 + 1,
        assertz(iso_repeat_count(N11)),
        N11 >= 3,
        !,
        retractall(iso_repeat_count(_))
    ),
    success
).
iso_case('8.15.3', (repeat_guard(0) -> true ; true), success).
iso_case('8.15.3', call(!), success).
iso_case('8.15.3', call(fail), failure).
iso_case('8.15.3', call(_), error(instantiation_error)).
iso_case('8.15.3', call(4), error(type_error(callable, 4))).
iso_case('8.15.3', call((fail, 4)), error(type_error(callable, (fail, 4)))).
iso_case('8.15.4', call(integer, 3), success).
iso_case('8.15.4', (call(functor(F4, c), 0), F4 == c), success).
iso_case('8.15.4', call(_, a), error(instantiation_error)).
iso_case('8.15.4', call(4, a), error(type_error(callable, 4))).
iso_case(
    '8.15.4',
    (
        functor(Fact1, iso_call_limit, 255),
        assertz(Fact1),
        functor(Allowed1, iso_call_limit, 248),
        call(Allowed1, a, b, c, d, e, f, g),
        abolish(iso_call_limit/255)
    ),
    success
).
iso_case(
    '8.15.4',
    (functor(Oversized1, iso_call_limit, 249), call(Oversized1, a, b, c, d, e, f, g)),
    error(representation_error(max_arity))
).
iso_case('8.15.3', iso_noncallable_body, error(type_error(callable, 4))).
iso_case('8.15.3', iso_unreached_noncallable_body, failure).
iso_case('8.15.5', false, failure).

% --- 8.16 Atomic term processing ---------------------------------------------
iso_case('8.16.1/letters', atom_length(abcde, 5), success).
iso_case('8.16.1/empty', atom_length('', 0), success).
iso_case('8.16.1', atom_length(_, _), error(instantiation_error)).
iso_case('8.16.1', atom_length(1.23, _), error(type_error(atom, 1.23))).
iso_case('8.16.1', atom_length(a, bad), error(type_error(integer, bad))).
iso_case('8.16.1', atom_length(a, -1), error(domain_error(not_less_than_zero, -1))).
iso_case('8.16.2', atom_concat(hello, ' world', 'hello world'), success).
iso_case('8.16.2', (atom_concat(T1, ' world', 'hello world'), T1 == hello), success).
iso_case('8.16.2', findall(_-_, atom_concat(_, _, abc), L1), success).
iso_case('8.16.2', atom_concat(_, _, _), error(instantiation_error)).
iso_case('8.16.2', atom_concat(1, b, _), error(type_error(atom, 1))).
iso_case('8.16.2', atom_concat(a, 2, _), error(type_error(atom, 2))).
iso_case('8.16.2', atom_concat(a, b, 3), error(type_error(atom, 3))).
iso_case('8.16.3', sub_atom(abracadabra, 0, 5, _, abrac), success).
iso_case('8.16.3', (sub_atom(abracadabra, _, 5, 0, S3), S3 == dabra), success).
iso_case('8.16.3', sub_atom(_, _, _, _, _), error(instantiation_error)).
iso_case('8.16.3', sub_atom(1, _, _, _, _), error(type_error(atom, 1))).
iso_case('8.16.3', sub_atom(a, -1, _, _, _), error(domain_error(not_less_than_zero, -1))).
iso_case('8.16.3', sub_atom(a, _, -1, _, _), error(domain_error(not_less_than_zero, -1))).
iso_case('8.16.3', sub_atom(a, _, _, -1, _), error(domain_error(not_less_than_zero, -1))).
iso_case('8.16.3', sub_atom(a, _, _, _, 1), error(type_error(atom, 1))).
iso_case('8.16.4', atom_chars('', []), success).
iso_case('8.16.4', atom_chars([], ['[', ']']), success).
iso_case('8.16.4', atom_chars(abc, [a, b, c]), success).
iso_case('8.16.4', (atom_chars(A3, [a, b, c]), A3 == abc), success).
% A bound first argument is converted and unified with the list, whatever it holds.
iso_case('8.16.4', (atom_chars(abc, [C4, C5, C6]), [C4, C5, C6] == [a, b, c]), success).
iso_case('8.16.4', atom_chars(abc, [_, _]), failure).
iso_case('8.16.4', atom_chars(_, _), error(instantiation_error)).
iso_case('8.16.4', atom_chars(1.0, _), error(type_error(atom, 1.0))).
iso_case('8.16.4', atom_chars(_, atom), error(type_error(list, atom))).
iso_case('8.16.4', atom_chars(_, [ab]), error(type_error(character, ab))).
iso_case('8.16.5', atom_codes(abc, [0'a, 0'b, 0'c]), success).
iso_case('8.16.5', (atom_codes(abc, [C7 | _]), C7 == 0'a), success).
iso_case('8.16.5', atom_codes(_, _), error(instantiation_error)).
iso_case('8.16.5', atom_codes(1, _), error(type_error(atom, 1))).
iso_case('8.16.5', atom_codes(_, [a]), error(type_error(integer, a))).
iso_case('8.16.5', atom_codes(_, [-1]), error(representation_error(character_code))).
iso_case('8.16.6/code', char_code(a, 0'a), success).
iso_case('8.16.6/character', (char_code(C1, 0'a), C1 == a), success).
iso_case('8.16.6', char_code(_, _), error(instantiation_error)).
iso_case('8.16.6', char_code(ab, _), error(type_error(character, ab))).
iso_case('8.16.6', char_code(_, a), error(type_error(integer, a))).
iso_case('8.16.7', number_chars(33, ['3', '3']), success).
iso_case('8.16.7', (number_chars(N1, ['3', '3']), N1 == 33), success).
iso_case('8.16.7', (number_chars(33, [C8, C9]), [C8, C9] == ['3', '3']), success).
iso_case('8.16.7', number_chars(_, [a]), error(syntax_error(illegal_number))).
iso_case('8.16.7', number_chars(atom, _), error(type_error(number, atom))).
iso_case('8.16.7', number_chars(_, atom), error(type_error(list, atom))).
iso_case('8.16.7', number_chars(_, ['3', ' ']), error(syntax_error(illegal_number))).
iso_case('8.16.8', number_codes(33, [0'3, 0'3]), success).
iso_case('8.16.8', number_codes(_, [0'a]), error(syntax_error(illegal_number))).
iso_case('8.16.8', number_codes(_, [a]), error(type_error(integer, a))).
iso_case('8.16.8', number_codes(_, [51, 32]), error(syntax_error(illegal_number))).
iso_case('8.16.8', (number_codes(33, L1), L1 == [0'3, 0'3]), success).
iso_case(
    '8.16.8',
    (atom_codes('1000000000000000000000000000000', L2), number_codes(N2, L2), N2 =:= 10 ^ 30),
    success
).

% --- 8.17 Implementation defined hooks ---------------------------------------
iso_case('8.17.1', (catch(throw(ball), Ball, true), Ball == ball), success).
iso_case('8.17.1', catch(true, _, fail), success).
iso_case('8.17.1', catch(_, never, true), error(instantiation_error)).
iso_case('8.17.1', catch(4, never, true), error(type_error(callable, 4))).
iso_case('8.17.1', catch(throw(ball), ball, 4), error(type_error(callable, 4))).
iso_case('8.17.1', catch(true, _, 4), success).
iso_case('8.17.1', throw(_), error(instantiation_error)).
iso_case('8.17.2/bounded', current_prolog_flag(bounded, false), success).
% Integers are unbounded, so the integer limit flags have no value.
iso_case('8.17.2/max_integer', current_prolog_flag(max_integer, _), failure).
iso_case('8.17.2/min_integer', current_prolog_flag(min_integer, _), failure).
iso_case('8.17.2/integer_rounding', current_prolog_flag(integer_rounding_function, toward_zero), success).
iso_case('8.17.2/max_arity', current_prolog_flag(max_arity, 255), success).
iso_case('8.17.2/char_conversion', current_prolog_flag(char_conversion, on), success).
iso_case('8.17.2/debug', current_prolog_flag(debug, off), success).
% This suite explicitly selects code lists; the directives below restore that value.
iso_case('8.17.2/double_quotes', current_prolog_flag(double_quotes, codes), success).
iso_case('8.17.2/unknown', current_prolog_flag(unknown, error), success).
iso_case('8.17.2', current_prolog_flag(not_a_flag, _), error(domain_error(prolog_flag, not_a_flag))).
iso_case('8.17.2', (\+ current_prolog_flag(F1, F1), var(F1)), success).
iso_case('8.17.2', current_prolog_flag(1, _), error(type_error(atom, 1))).
iso_case('8.17.3', set_prolog_flag(_, codes), error(instantiation_error)).
iso_case('8.17.3', set_prolog_flag(double_quotes, _), error(instantiation_error)).
iso_case('8.17.3', set_prolog_flag(1, codes), error(type_error(atom, 1))).
iso_case('8.17.3', set_prolog_flag(not_a_flag, value), error(domain_error(prolog_flag, not_a_flag))).
iso_case('8.17.3', set_prolog_flag(double_quotes, strings), error(domain_error(flag_value, double_quotes+strings))).
iso_case('8.17.1/readonly', set_prolog_flag(bounded, true), error(permission_error(modify, flag, bounded))).
iso_case('8.17.3', set_prolog_flag(bounded, false), error(permission_error(modify, flag, bounded))).
iso_case('8.17.3', set_prolog_flag(max_integer, 0), error(domain_error(flag_value, max_integer+0))).
iso_case('8.17.3', set_prolog_flag(min_integer, 0), error(domain_error(flag_value, min_integer+0))).
iso_case(
    '8.17.3',
    set_prolog_flag(integer_rounding_function, toward_zero),
    error(permission_error(modify, flag, integer_rounding_function))
).
iso_case('8.17.3', set_prolog_flag(max_arity, 255), error(permission_error(modify, flag, max_arity))).
iso_case(
    '8.17.3',
    (
        set_prolog_flag(char_conversion, on),
        set_prolog_flag(char_conversion, off),
        set_prolog_flag(double_quotes, chars),
        set_prolog_flag(double_quotes, atom),
        set_prolog_flag(double_quotes, codes),
        set_prolog_flag(unknown, warning),
        set_prolog_flag(unknown, fail),
        set_prolog_flag(unknown, error)
    ),
    success
).
iso_case('8.17.1/toggle_debug', (set_prolog_flag(debug, on), current_prolog_flag(debug, on), set_prolog_flag(debug, off)), success).

% --- 8.18 Logic and control --------------------------------------------------
iso_case('8.18.1', halt(_), error(instantiation_error)).
iso_case('8.18.1', halt(stopped), error(type_error(integer, stopped))).

% Used by 8.15.3; a goal that is defined so the case tests control flow, not existence.
repeat_guard(0).
iso_noncallable_body :- 4.
iso_unreached_noncallable_body :- fail, 4.

% --- 7.1 Terms, read back from text ------------------------------------------
iso_case('7.1.1', reads_as('foo', foo), success).
iso_case('7.1.1', reads_as('[]', []), success).
iso_case('7.1.2', reads_as('123', 123), success).
iso_case('6.4.4/negative', reads_as('-123', -123), success).
iso_case('6.4.4/character', reads_as('0''a', 97), success).
iso_case('6.4.4/hex', reads_as('0x1f', 31), success).
iso_case('6.4.4/octal', reads_as('0o17', 15), success).
iso_case('6.4.4/binary', reads_as('0b101', 5), success).
iso_case('6.4.5/decimal', reads_as('1.0', 1.0), success).
iso_case('6.4.5/exponent', reads_as('1.0e2', 100.0), success).
iso_case(
    '6.4.4',
    (
        catch(read_atom('1e2', _, []), error(syntax_error(_), _), ExponentWithoutPointCaught = true),
        ExponentWithoutPointCaught == true
    ),
    success
).
iso_case(
    '6.4.2',
    (atom_codes(HexQuotedSource, [39, 92, 120, 52, 49, 92, 39]), reads_as(HexQuotedSource, 'A')),
    success
).
iso_case(
    '6.4.2',
    (atom_codes(OctalStringSource, [34, 92, 49, 48, 49, 92, 34]), reads_as(OctalStringSource, [65])),
    success
).
iso_case(
    '6.4.4',
    (atom_codes(HexCharacterCodeSource, [48, 39, 92, 120, 52, 49, 92]), reads_as(HexCharacterCodeSource, 65)),
    success
).
iso_case(
    '6.4.4',
    (atom_codes(OctalCharacterCodeSource, [48, 39, 92, 49, 48, 49, 92]), reads_as(OctalCharacterCodeSource, 65)),
    success
).
iso_case('6.3.3/functional', reads_as('f(a, b)', f(a, b)), success).
iso_case('6.3.5/list', reads_as('[a, b]', [a, b]), success).
iso_case('6.3.5/tail', reads_as('[a|b]', [a|b]), success).
iso_case('6.3.6/curly', reads_as('{a}', {a}), success).

% --- 7.2 Operators, and how priority decides structure ------------------------
iso_case('6.3.4/precedence', reads_as('1 + 2 * 3', +(1, *(2, 3))), success).
iso_case('6.3.4/parentheses', reads_as('(1 + 2) * 3', *(+(1, 2), 3)), success).
iso_case('6.3.4/left', reads_as('1 - 2 - 3', -(-(1, 2), 3)), success).
iso_case('6.3.4/right', reads_as('1 ^ 2 ^ 3', ^(1, ^(2, 3))), success).
iso_case('7.2.1', reads_as('- (1)', -(1)), success).
iso_case('7.2.1', reads_as('a :- b, c', ':-'(a, ','(b, c))), success).
iso_case('7.2.1', reads_as('\\+ a', \+(a)), success).
iso_case('7.2.1', reads_as('f(-)', f(-)), success).
iso_case('7.2.1', reads_as('[-]', [-]), success).
iso_case('7.2.1', reads_as('left ''is'' right', is(left, right)), success).

% --- 7.10 Writing terms -------------------------------------------------------
iso_case('7.10.5', writeq_gives(foo, foo), success).
iso_case('7.10.5', writeq_gives([], '[]'), success).
iso_case('7.10.5', writeq_gives(1 + 2, '1+2'), success).
iso_case('7.10.5', writeq_gives(1 + 2 * 3, '1+2*3'), success).
iso_case('7.10.5/parentheses', writeq_gives((1 + 2) * 3, '(1+2)*3'), success).
iso_case('8.14.2.5/writeq_associativity', writeq_gives(1 - (2 - 3), '1-(2-3)'), success).
iso_case('7.10.5/prefix_minus', writeq_gives(-(1), '- (1)'), success).
iso_case('7.10.5', writeq_gives(f(-1), 'f(-1)'), success).
iso_case('7.10.5/list', writeq_gives([a, b], '[a,b]'), success).
iso_case('7.10.5/tail', writeq_gives([a|b], '[a|b]'), success).
iso_case('7.10.5/curly', writeq_gives({a}, '{a}'), success).
iso_case('7.10.5', writeq_gives(1.0, '1.0'), success).
iso_case('8.14.2.5/write_unquoted', write_gives('a b', 'a b'), success).
% A quoted atom is written so that it reads back: quote, backslash, n, quote.
iso_case('7.10.5', writeq_codes('\n', [39, 92, 110, 39]), success).
iso_case('7.10.5', writeq_codes('a\rb', [39, 97, 92, 114, 98, 39]), success).
iso_case('7.10.5', writeq_codes('a b', [39, 97, 32, 98, 39]), success).
iso_case('7.10.5', writeq_codes('', [39, 39]), success).
iso_case(
    '7.10.4',
    (captured_atom(write_term(f(X9, X9, Y9), [variable_names(['A'=X9, 'B'=Y9])]), Written1), Written1 == 'f(A,A,B)'),
    success
).
iso_case(
    '7.10.4',
    (captured_atom(write_term(X10, [variable_names([first=X10, second=X10])]), Written2), Written2 == first),
    success
).

% --- 7.8 Control constructs ---------------------------------------------------
iso_case('7.8.1/succeed', true, success).
iso_case('7.8.2/fail', fail, failure).
iso_case('7.8.3', call(true), success).
iso_case('7.8.4', (!, fail ; true), failure).
iso_case('7.8.5', (fail, _X8), failure).
iso_case('7.8.6', (true ; fail), success).
iso_case('7.8.7', (fail -> true ; true), success).
iso_case('7.8.7', (true -> fail ; true), failure).
iso_case('7.8.8', catch(true, _, true), success).
iso_case('7.8.9', catch(fail, _, true), failure).

% --- 8.11 Stream selection and control ----------------------------------------
iso_case('8.11.5.5/unbound_source', open(_, read, _), error(instantiation_error)).
iso_case('8.11.5', open(f, _, _), error(instantiation_error)).
iso_case('8.11.5', open(f, sideways, _), error(domain_error(io_mode, sideways))).
iso_case('8.11.5', open(1, read, _), error(domain_error(source_sink, 1))).
iso_case('8.11.5', open(f, read, bound), error(uninstantiation_error(bound))).
iso_case('8.11.5/bad_type', open(f, write, _, [type(other)]), error(domain_error(stream_option, type(other)))).
iso_case('8.11.5', open(f, write, _, [unknown(_)]), error(domain_error(stream_option, unknown(_)))).
iso_case('8.11.5', open(f, write, _, [type(1)]), error(domain_error(stream_option, type(1)))).
iso_case('8.11.5/unbound_type', open(f, write, _, [type(_)]), error(instantiation_error)).
iso_case('8.11.5', open(f, write, _, [reposition(other)]), error(domain_error(stream_option, reposition(other)))).
iso_case('8.11.5', open(f, write, _, [reposition(1)]), error(domain_error(stream_option, reposition(1)))).
iso_case('8.11.5', open(f, write, _, [reposition(_)]), error(instantiation_error)).
iso_case('8.11.5', open(f, write, _, [eof_action(other)]), error(domain_error(stream_option, eof_action(other)))).
iso_case('8.11.5', open(f, write, _, [eof_action(1)]), error(domain_error(stream_option, eof_action(1)))).
iso_case('8.11.5', open(f, write, _, [eof_action(_)]), error(instantiation_error)).
iso_case('8.11.5', open(file, 1, _, [_]), error(instantiation_error)).
iso_case('8.11.5', open(1, 2, bound, atom), error(type_error(atom, 2))).
iso_case('8.11.5', open(1, read, _, atom), error(type_error(list, atom))).
iso_case('8.11.5', open(1, sideways, bound, []), error(uninstantiation_error(bound))).
iso_case('8.11.5', open(1, sideways, _, []), error(domain_error(source_sink, 1))).
iso_case('8.11.5', open(file, sideways, _, [bad]), error(domain_error(io_mode, sideways))).
iso_case('8.11.5/bound_stream', open(file, write, bound, [bad]), error(uninstantiation_error(bound))).
iso_case(
    '8.11.5',
    open(f, write, _, [alias(user_output)]),
    error(permission_error(open, source_sink, alias(user_output)))
).
iso_case('8.11.6/free', close(_), error(instantiation_error)).
iso_case('8.11.6/missing', close(no_such_stream), error(existence_error(stream, no_such_stream))).
iso_case('8.11.6/force_false', close(user_output, [force(false)]), success).
iso_case('8.11.6/force_true', close(user_output, [force(true)]), success).
iso_case('8.11.6', close(user_output, _), error(instantiation_error)).
iso_case('8.11.6/unbound_force', close(user_output, [force(_)]), error(instantiation_error)).
iso_case('8.11.6/bad_force', close(user_output, [force(other)]), error(domain_error(close_option, force(other)))).
iso_case('8.11.6', close(user_output, [unknown(_)]), error(domain_error(close_option, unknown(_)))).
iso_case('8.11.6', close(user_output, [force(1)]), error(domain_error(close_option, force(1)))).
iso_case('8.11.6', close(user_output, atom), error(type_error(list, atom))).
iso_case('8.11.6', close(_, atom), error(instantiation_error)).
iso_case('8.11.6', close(no_such_stream, [_]), error(instantiation_error)).
iso_case('8.11.6', close(no_such_stream, atom), error(type_error(list, atom))).
iso_case('8.11.6', close(f(1), [bad]), error(domain_error(stream_or_alias, f(1)))).
iso_case('8.11.6', close(no_such_stream, [bad]), error(domain_error(close_option, bad))).
iso_case('8.11.7', (current_output(S4), \+ var(S4)), success).
iso_case('8.11.1/bad_stream', current_input(foo), error(domain_error(stream, foo))).
iso_case('8.11.2/bad_stream', current_output(1), error(domain_error(stream, 1))).
iso_case('8.11.4/missing', set_output(no_such_stream), error(existence_error(stream, no_such_stream))).
iso_case('8.11.3/missing', set_input(no_such_stream), error(existence_error(stream, no_such_stream))).
iso_case('8.11.3/output_stream', set_input(user_output), error(permission_error(input, stream, user_output))).
iso_case('8.11.4/input_stream', set_output(user_input), error(permission_error(output, stream, user_input))).
iso_case('8.11.8', set_input('$stream'(-1)), error(domain_error(stream_or_alias, '$stream'(-1)))).
iso_case(
    '8.11.8',
    set_output('$stream'(4294967299)),
    error(domain_error(stream_or_alias, '$stream'(4294967299)))
).
iso_case('8.11.9/unbound', set_stream_position(user_input, _), error(instantiation_error)).
iso_case('8.11.9/bad_position', set_stream_position(user_input, foo), error(domain_error(stream_position, foo))).
iso_case(
    '8.11.11',
    set_stream_position(no_such_stream, '$stream_position'(0, 0, 0, 0)),
    error(existence_error(stream, no_such_stream))
).
iso_case(
    '8.11.11',
    set_stream_position(f(1), '$stream_position'(0, 0, 0, 0)),
    error(domain_error(stream_or_alias, f(1)))
).
iso_case(
    '8.11.11',
    set_stream_position(user_input, '$stream_position'(0, 0, 0, 0)),
    error(permission_error(reposition, stream, user_input))
).
iso_case('8.11.11', set_stream_position(f(1), foo), error(domain_error(stream_or_alias, f(1)))).
iso_case('8.11.11', set_stream_position(no_such_stream, foo), error(domain_error(stream_position, foo))).

% --- 8.12 Character input and output ------------------------------------------
iso_case('8.12.1', get_char(no_such_stream, _), error(existence_error(stream, no_such_stream))).
iso_case('8.12.1', get_char(user_output, _), error(permission_error(input, stream, user_output))).
iso_case('8.12.1', get_char(1), error(type_error(in_character, 1))).
iso_case('8.12.1', get_char(foo), error(type_error(in_character, foo))).
iso_case('8.12.1', get_code(-1), success).
iso_case('8.12.1', get_code(a), error(type_error(integer, a))).
iso_case('8.12.1', get_code(-2), error(representation_error(in_character_code))).
iso_case('8.12.1', get_code(user_output, _), error(permission_error(input, stream, user_output))).
iso_case('8.12.1', get_code(no_such_stream, _), error(existence_error(stream, no_such_stream))).
iso_case('8.12.1', get_code(f(1), _), error(domain_error(stream_or_alias, f(1)))).
iso_case('8.12.1', get_char(_, bad), error(instantiation_error)).
iso_case('8.12.1/get_char_character_before_existence', get_char(no_such_stream, bad), error(type_error(in_character, bad))).
iso_case('8.12.1/get_code_integer_before_existence', get_code(no_such_stream, bad), error(type_error(integer, bad))).
iso_case('8.12.1', get_code(user_output, -2), error(permission_error(input, stream, user_output))).
iso_case('8.12.2', peek_char(no_such_stream, _), error(existence_error(stream, no_such_stream))).
iso_case('8.12.2/peek_char_invalid_character', peek_char(foo), error(type_error(in_character, foo))).
iso_case('8.12.3', peek_code(-1), success).
iso_case('8.12.2/peek_code_invalid_code', peek_code(a), error(type_error(integer, a))).
iso_case('8.12.3', peek_code(user_output, _), error(permission_error(input, stream, user_output))).
iso_case('8.12.3', put_char(user_output, _), error(instantiation_error)).
iso_case('8.12.3', put_char(user_output, ab), error(type_error(character, ab))).
iso_case('8.12.3', put_char(user_input, a), error(permission_error(output, stream, user_input))).
iso_case('8.12.3', put_char(user_input, _), error(instantiation_error)).
iso_case('8.12.3', put_char(no_such_stream, bad), error(type_error(character, bad))).
iso_case('8.12.3/put_code', (captured_codes(put_code(97), C2), C2 == [97]), success).
iso_case('8.12.5', put_code(_), error(instantiation_error)).
iso_case('8.12.5', put_code(a), error(type_error(integer, a))).
iso_case('8.12.5', put_code(-1), error(representation_error(character_code))).
iso_case('8.12.5', put_code(user_input, 97), error(permission_error(output, stream, user_input))).
iso_case('8.12.5', put_code(no_such_stream, bad), error(type_error(integer, bad))).
iso_case('8.12.5', put_code(user_input, -1), error(permission_error(output, stream, user_input))).

% --- 8.13 Byte input and output -----------------------------------------------
iso_case('8.13.1', get_byte(no_such_stream, _), error(existence_error(stream, no_such_stream))).
iso_case('8.13.1', get_byte(user_output, _), error(permission_error(input, stream, user_output))).
iso_case('8.13.1/get_byte_text_stream', get_byte(user_input, _), error(permission_error(input, text_stream, user_input))).
iso_case('8.13.1', get_byte(no_such_stream, 256), error(type_error(in_byte, 256))).
iso_case('8.13.2/peek_byte_text_stream', peek_byte(user_input, _), error(permission_error(input, text_stream, user_input))).
iso_case('8.13.3', put_byte(user_input, 0), error(permission_error(output, stream, user_input))).
iso_case('8.13.3', put_byte(user_output, 0), error(permission_error(output, text_stream, user_output))).
iso_case('8.13.3', put_byte(user_output, _), error(instantiation_error)).
iso_case('8.13.3', put_byte(no_such_stream, 256), error(type_error(byte, 256))).

% --- 8.14 Term input and output -----------------------------------------------
iso_case('8.14.1', read_term(no_such_stream, _, []), error(existence_error(stream, no_such_stream))).
iso_case('8.14.1', read_term(user_output, _, []), error(permission_error(input, stream, user_output))).
iso_case('8.14.1', read_term(_, [nonsense(x)]), error(domain_error(read_option, nonsense(x)))).
iso_case('8.14.1/unbound_option', read_term(_, [_]), error(instantiation_error)).
iso_case('8.14.1', read_term(_, atom), error(type_error(list, atom))).
iso_case('8.14.1', read_term(_, _, atom), error(instantiation_error)).
iso_case('8.14.1', read_term(f(1), _, atom), error(domain_error(stream_or_alias, f(1)))).
iso_case('8.14.1', read_term(no_such_stream, _, [_]), error(instantiation_error)).
iso_case('8.14.1/bad_option', read_term(no_such_stream, _, [bad]), error(domain_error(read_option, bad))).
iso_case('8.14.1', read_term(user_output, _, [bad]), error(domain_error(read_option, bad))).
iso_case(
    '8.14.1',
    (read_atom('576460752303423488', R1, []), R1 =:= 2 ^ 59),
    success
).
iso_case(
    '8.14.1',
    (read_atom('-576460752303423489', R2, []), R2 =:= -(2 ^ 59) - 1),
    success
).
iso_case(
    '8.14.1',
    (read_atom('999999999999999999999999999999', R3, []), R3 =:= 10 ^ 30 - 1),
    success
).
iso_case(
    '8.14.1',
    (read_atom('-999999999999999999999999999999', R4, []), R4 =:= 1 - 10 ^ 30),
    success
).
iso_case(
    '8.14.1',
    (read_atom('f(999999999999999999999999999999)', R5, []), arg(1, R5, A5), A5 =:= 10 ^ 30 - 1),
    success
).
iso_case(
    '8.14.1',
    (compound_source(256, MaxAritySource), read_atom(MaxAritySource, _, [])),
    error(representation_error(max_arity))
).
iso_case('8.14.1', (read_atom('f(A,B,A)', _, [singletons(S7)]), S7 = ['B'=_]), success).
iso_case('8.14.1', (read_atom('f(A,_,A)', _, [variables(V7)]), V7 = [_, _]), success).
iso_case('8.14.1', read_atom('f(A,A)', _, [singletons([])]), success).
iso_case('8.14.2', write(no_such_stream, a), error(existence_error(stream, no_such_stream))).
iso_case('8.14.2/bad_option', write_term(a, [nonsense(x)]), error(domain_error(write_option, nonsense(x)))).
iso_case('8.14.2/unbound_quoted', write_term(a, [quoted(_)]), error(instantiation_error)).
iso_case('8.14.2/bad_quoted', write_term(a, [quoted(on)]), error(domain_error(write_option, quoted(on)))).
iso_case('8.14.2', write_term(a, [numbervars(1)]), error(domain_error(write_option, numbervars(1)))).
iso_case('8.14.2', write_term(a, [unknown(_)]), error(domain_error(write_option, unknown(_)))).
iso_case('8.14.2', write_term(a, [variable_names(_)]), error(instantiation_error)).
iso_case('8.14.2', write_term(a, [variable_names([_])]), error(instantiation_error)).
iso_case(
    '8.14.2',
    write_term(a, [variable_names(not_a_list)]),
    error(domain_error(write_option, variable_names(not_a_list)))
).
iso_case('8.14.2', write_term(user_input, a, []), error(permission_error(output, stream, user_input))).
iso_case('8.14.2', write_term(_, a, []), error(instantiation_error)).
iso_case('8.14.2', write_term(_, x, atom), error(instantiation_error)).
iso_case('8.14.2', write_term(f(1), x, [_]), error(instantiation_error)).
iso_case('8.14.2', write_term(f(1), x, atom), error(type_error(list, atom))).
iso_case('8.14.2', write_term(no_such_stream, x, [bad]), error(domain_error(write_option, bad))).
iso_case('8.14.2', write_term(user_input, x, [bad]), error(domain_error(write_option, bad))).
iso_case(
    '8.14.2',
    (captured_atom(write_term('$VAR'(27), [numbervars(true)]), A6), A6 == 'B1'),
    success
).
iso_case('8.14.2/ignore_ops', (captured_atom(write_term(1 + 2, [ignore_ops(true)]), A4), A4 == '+(1,2)'), success).
iso_case('8.14.2', (captured_atom(write_term('a b', [quoted(true)]), A5), atom_length(A5, 5)), success).
iso_case('8.14.4', (current_op(P1, xfx, ':-'), P1 =:= 1200), success).
iso_case('8.14.4', current_op(a, _, _), error(domain_error(operator_priority, a))).
iso_case('8.14.4', current_op(_, nonsense, _), error(domain_error(operator_specifier, nonsense))).
iso_case('8.14.4', current_op(_, _, 1), error(type_error(atom, 1))).
iso_case('8.14.4', current_op(1200, xfx, '-->'), success).
iso_case(
    '8.14.4',
    (
        op(333, xfx, snapshot_old),
        findall(N8, (current_op(_, _, N8), op(0, xfx, snapshot_old)), OldNames),
        iso_member(snapshot_old, OldNames)
    ),
    success
).
iso_case(
    '8.14.4',
    (
        findall(N9, (current_op(_, _, N9), op(333, xfx, snapshot_new)), NewNames),
        \+ iso_member(snapshot_new, NewNames),
        op(0, xfx, snapshot_new)
    ),
    success
).
iso_case('8.14.12', (char_conversion(q, r), current_char_conversion(q, r)), success).
iso_case('8.14.5/free_source', char_conversion(_, a), error(instantiation_error)).
iso_case('8.14.5/free_target', char_conversion(a, _), error(instantiation_error)).
iso_case('8.14.12', char_conversion(ab, a), error(representation_error(character))).
iso_case('8.14.12', char_conversion(a, 1), error(representation_error(character))).
iso_case('8.14.6/mismatch', current_char_conversion(q, s), failure).
iso_case('8.14.13', current_char_conversion(ab, _), error(type_error(character, ab))).
iso_case('8.14.13', current_char_conversion(_, 1), error(type_error(character, 1))).
iso_case('8.14.13', (char_conversion(q, q), \+ current_char_conversion(q, _)), success).
iso_case(
    '8.14.13',
    (
        char_conversion(z, x),
        read_atom(z, z, []),
        set_prolog_flag(char_conversion, on),
        read_atom(z, x, []),
        set_prolog_flag(char_conversion, off)
    ),
    success
).
iso_case(
    '8.14.12',
    (
        char_code(SingleQuote, 39),
        char_code(DoubleQuote, 34),
        char_conversion(z, x),
        char_conversion(SingleQuote, x),
        char_conversion(DoubleQuote, x),
        set_prolog_flag(char_conversion, on),
        atom_codes(SingleQuoted, [39, 122, 39]),
        read_atom(SingleQuoted, z, []),
        set_prolog_flag(double_quotes, atom),
        atom_codes(DoubleQuoted, [34, 122, 34]),
        read_atom(DoubleQuoted, z, []),
        set_prolog_flag(double_quotes, codes),
        set_prolog_flag(char_conversion, off),
        char_conversion(z, z),
        char_conversion(SingleQuote, SingleQuote),
        char_conversion(DoubleQuote, DoubleQuote)
    ),
    success
).
iso_case(
    '8.14.12',
    (
        char_conversion(a, x),
        set_prolog_flag(char_conversion, on),
        atom_codes(CharacterCodeLiteral, [48, 39, 97]),
        read_atom(CharacterCodeLiteral, 97, []),
        set_prolog_flag(char_conversion, off),
        char_conversion(a, a)
    ),
    success
).

% --- 8.16 Atomic term processing, remaining modes ------------------------------
iso_case('8.16.2', (atom_concat(A6, B6, ab), A6 == '', B6 == ab), success).
iso_case('8.16.2/splits', findall(A7-B7, atom_concat(A7, B7, ab), [''-ab, a-b, ab-'']), success).
iso_case('8.16.3/positions', findall(S5, sub_atom(abc, _, 1, _, S5), [a, b, c]), success).
iso_case('8.16.3', (sub_atom(abc, 1, 1, A8, S6), A8 =:= 1, S6 == b), success).
iso_case('8.16.3', sub_atom(abc, 0, 4, _, _), failure).
iso_case('8.16.4', atom_chars('1.0', ['1', '.', '0']), success).
iso_case('8.16.5', (atom_codes(A9, [0'a]), A9 == a), success).
iso_case('8.16.6', char_code(_, -1), error(representation_error(character_code))).
iso_case('8.16.7', (number_chars(N2, [' ', '3']), N2 == 3), success).
iso_case('8.16.7', number_chars(_, ['3', 'a']), error(syntax_error(illegal_number))).
iso_case('8.16.7', number_chars(_, ['1', e, '2']), error(syntax_error(illegal_number))).
iso_case('8.16.8', number_codes(_, [49, 101, 50]), error(syntax_error(illegal_number))).

% --- StrictIso processor profile ----------------------------------------------
iso_case('5.5', reads_as('"ab"', [0'a, 0'b]), success).
iso_case('5.5', atom_length('😀', 1), success).
iso_case(
    '5.5',
    catch(
        call(msort([b, a], _)),
        error(existence_error(procedure, msort/2), _),
        true
    ),
    success
).

% --- Runner ------------------------------------------------------------------
% Writes one line per case: PASS or FAIL with what was expected and what happened.
% Running the suite in Prolog keeps it portable to another system for comparison.

run_conformance :-
    findall(case(Id, Goal, Expected), iso_case(Id, Goal, Expected), Cases),
    run_cases(Cases),
    count_cases(Cases, Total),
    write('cases '), write(Total), nl.

run_cases([]).
run_cases([case(Id, Goal, Expected)|Rest]) :-
    run_case(Id, Goal, Expected),
    run_cases(Rest).

count_cases([], 0).
count_cases([_|Rest], Count) :-
    count_cases(Rest, RestCount),
    Count is RestCount + 1.

run_case(Id, Goal, Expected) :-
    outcome(Goal, Actual),
    (   matches(Expected, Actual)
    ->  write('PASS '), writeq(Id), nl
    ;   write('FAIL '), writeq(Id), write(' | goal '), writeq(Goal),
        write(' | expected '), writeq(Expected), write(' | got '), writeq(Actual), nl
    ).

% A case is run once: a second solution is of no interest, and leaving a choice
% point behind would let a later case backtrack into this one.
% Whatever the goal writes is captured rather than left to interleave with the
% report, which would make a case like write_canonical/1 unreadable to a harness.
outcome(Goal, Actual) :-
    current_output(Previous),
    open('iso_conformance_capture.tmp', write, Capture),
    set_output(Capture),
    catch(
        (call(Goal) -> Result = success ; Result = failure),
        Ball,
        ball_outcome(Ball, Result)
    ),
    set_output(Previous),
    close(Capture),
    Actual = Result.

ball_outcome(error(Formal, _), error(Formal)) :- !.
ball_outcome(Ball, thrown(Ball)).

% The context of an error is implementation defined, so only the formal part is
% compared; anything else has to match exactly.
matches(error(Formal), error(Actual)) :-
    !,
    subsumes_term(Formal, Actual),
    subsumes_term(Actual, Formal).
matches(Expected, Actual) :- Expected == Actual.
