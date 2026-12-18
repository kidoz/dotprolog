% Each named check must yield exactly one answer under both language profiles.
% Collect all alternatives when the operation itself is nondeterministic.
boundary_error(Goal, Expected) :-
    catch((call(Goal) -> Result = succeeded ; Result = failed), error(Actual, _), Result = caught(Actual)),
    Result == caught(Expected).

% The free witness groups solutions. Quantification removes only that grouping.
boundary_pair(x, b).
boundary_pair(y, a).
boundary_pair(x, b).
boundary_member(X, [X|_]).
boundary_member(X, [_|Xs]) :- boundary_member(X, Xs).
boundary_case(witness_groups, (
    findall(K-L, bagof(V, boundary_pair(K,V), L), Groups),
    Groups == [x-[b,b], y-[a]])).
boundary_case(existential_bag, (
    findall(L, bagof(V, K^boundary_pair(K,V), L), Bags),
    Bags == [[b,a,b]])).
boundary_case(existential_set, (
    findall(L, setof(V, K^boundary_pair(K,V), L), Sets),
    Sets == [[a,b]])).
% The variables and their corresponding f/1 terms must be in the same order.
boundary_case(set_order, (
    setof(X, boundary_member(X,[V,U,f(U),f(V)]), [A,B,C,D]),
    A \== B, C == f(A), D == f(B),
    \+ setof(Y, boundary_member(Y,[T,S,f(S),f(T)]), [a,b,f(b),f(a)]))).
boundary_case(once_commits, (
    findall(V, once(boundary_pair(_,V)), Values), Values == [b])).
boundary_case(if_then, (
    findall(V, (boundary_pair(_,V) -> (true ; V=b)), Values), Values == [b,b])).
boundary_case(conditional_cut, (((! -> fail), true) ; true)).
boundary_case(static_control, boundary_error(
    asserta((call(_) :- true)), permission_error(modify,static_procedure,call/1))).
boundary_case(builtin_operators, (
    current_op(400,yfx,div), current_op(200,fy,+), current_prolog_flag(double_quotes,chars))).

% Keep changes inside one engine. The empty declaration survives the last removal.
:- dynamic(boundary_queue/1).
boundary_case(database_order, (
    \+ boundary_queue(_),
    assertz(boundary_queue(middle)), asserta(boundary_queue(first)), assertz(boundary_queue(last)),
    findall(V, retract(boundary_queue(V)), Items), Items == [first,middle,last],
    current_predicate(boundary_queue/1), \+ boundary_queue(_))).
boundary_case(rule_round_trip, (
    assertz((boundary_queue(X) :- X = saved)),
    clause(boundary_queue(Head), Body), var(Head), Body == (Head = saved),
    retract((boundary_queue(Y) :- Y = saved)), \+ boundary_queue(_))).
boundary_case(binding_rollback, (
    (f(X,X) = f(a,b) ; var(X), X = preserved), X == preserved)).
boundary_case(term_order, (
    sort([z, f(a), 1, 2.0, X, 0, a, 1.0, f(a,b), g(a), f(b)], Terms),
    Terms == [X,1.0,2.0,0,1,a,z,f(a),f(b),g(a),f(a,b)])).
boundary_case(variable_order, (
    sort([X,Y,X], Ordered), sort([Y,X,Y], Again), Ordered == Again,
    Ordered = [A,B], A @< B, var(X), var(Y), X \== Y)).
boundary_case(character_round_trip, (
    atom_codes('aλ', Codes), Codes == [97,955], atom_chars('aλ', Chars), Chars == [a,'λ'])).

% Exact result types, including arithmetic above the signed 64-bit range.
boundary_case(integer_product, (
    A is 4294967296 * 4294967296, A == 18446744073709551616,
    B is A - 1, B == 18446744073709551615, C is B + 1, C == A)).
boundary_case(signed_division, (
    Q is -17 // 5, R is -17 rem 5, M is -17 mod 5,
    [Q,R,M] == [-3,-2,3], -17 =:= Q * 5 + R,
    % 2^64 leaves 1 on division by 5. Only mod takes the divisor's sign.
    N = 18446744073709551616,
    A is -N mod 5, B is N mod -5, C is -N rem 5, D is N rem -5,
    E is (N + 4) mod -5,
    [A,B,C,D,E] == [4,-4,-1,1,0])).
boundary_case(sign_and_magnitude, (
    A is -(2 + 3), B is abs(A), C is sign(A), D is sign(0), E is sign(2.5),
    [A,B,C,D,E] == [-5,5,-1,0,1.0])).
boundary_case(float_parts, (
    I is float_integer_part(-3.75), F is float_fractional_part(-3.75),
    [I,F] == [-3.0,-0.75])).
boundary_case(signed_bits, (
    A is -5 /\ 7, B is -8 \/ 3, C is -7 >> 1, D is -3 << 2, E is \ 0,
    [A,B,C,D,E] == [3,-5,-4,-12,-1])).

% ISO Part 1 Cor.1, 9.1.7 examples 21, 23, 24 and 48.
boundary_case(corrected_division, (
    A is 7 // 35, B is 140 // (3+11), C is 20.164 / (3.2+11), D is float(5 // 3),
    [A,B,D] == [0,10,1.0], float(C), abs(C - 1.42) < 1.0e-14)).
boundary_case(corrected_exp_log, (
    A is exp(1), abs(A - 2.718281828459045) < 1.0e-14, abs(log(A) - 1.0) < 1.0e-14)).
boundary_case(evaluable_error, (
    boundary_error(_ is foo /\ 3, type_error(evaluable,foo/0)),
    boundary_error(_ is foo \/ 3, type_error(evaluable,foo/0)),
    boundary_error(_ is foo << 3, type_error(evaluable,foo/0)),
    boundary_error(_ is foo >> 3, type_error(evaluable,foo/0)))).
boundary_case(negative_power, boundary_error(_ is 2 ^ (-3), type_error(float,2))).
boundary_case(mixed_overflow, boundary_error(_ is 1.0 + (10 ^ 400), evaluation_error(float_overflow))).
boundary_case(exp_underflow, boundary_error(_ is exp(-1000), evaluation_error(underflow))).

% At 2^53 the two halfway integers round in opposite directions.
boundary_case(convert_ties, (
    A is float(9007199254740993), B is float(9007199254740995),
    [A,B] == [9007199254740992.0,9007199254740996.0])).
boundary_case(add_ties, (
    A is 9007199254740992.0 + 1.0, B is 9007199254740994.0 + 1.0,
    [A,B] == [9007199254740992.0,9007199254740996.0])).
boundary_case(round_neighbors, (
    A is round(0.49999999999999994), B is round(0.5), C is round(-0.5),
    [A,B,C] == [0,1,0])).
boundary_case(flag_domain, boundary_error(
    set_prolog_flag(date, 'July 1988'), domain_error(prolog_flag,date))).
