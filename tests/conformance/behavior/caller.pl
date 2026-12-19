:- body(behavior_client).
:- import(behavior_source).

% Part 1, 7.8.3–4. Only the direct cut discards the caller's alternatives.
direct_cut(X) :- pick(X), !.
direct_cut(other).
opaque_cut(X) :- pick(X), call(!).
opaque_cut(other).

% Part 1, 7.8.9–10. Recovery runs on redo and can itself offer alternatives.
redo_throw(X) :- catch(late(X), retry, (X = recovered ; X = last)).

% Part 1, 7.7. A non-callable goal raises an error only when reached.
deferred_error(X) :-
    catch((invalid, X = unexpected), error(Formal, _),
          (Formal == type_error(callable, 42), X = caught)).
unreachable(unexpected) :- guarded.

% Bindings made by a failed probe must not constrain the following goal.
negation(X) :- \+ (pick(X), fail), var(X), pick(X).
failed_unification(X) :- pick(Y), pair(X, Y) \= pair(bound, c), var(X), X = Y.

% Commit only the condition. Keep the then branch and the next clause live.
conditional(X) :- (pick(Y) -> (X = Y ; X = then_again) ; X = wrong).
conditional(fallback).

% Part 1, 7.5.4. The running call keeps old. The next call sees new.
snapshot(X) :- current_item(X), (X == first -> change ; true).
fresh(X) :- current_item(X).

% Part 2, 6.6. The imported predicate resolves local/1 in its defining module.
local(client).
module_lookup(X) :- imported(X).
module_lookup(X) :- local(X).

% Part 3. Check repeated parses, the remaining input and ordinary failure.
grammar(X) :- phrase(token(X), [t, rest], Tail), Tail == [rest].
mismatch(X) :- phrase(token(X), [wrong]).

% Part 1, 9.1. Answer atoms identify which exact results survived the call.
wide_product(exact) :-
    value_of(576460752303423487 + 1, A), A == 576460752303423488,
    value_of(A * 32, B), B == 18446744073709551616,
    value_of(B - 18446744073709551617, C), C == -1.
negative_divisor(truncated) :-
    current_prolog_flag(integer_rounding_function, toward_zero),
    value_of(23 // (-5), Q), value_of(23 rem (-5), R), [Q,R] == [-4,3].
negative_divisor(floored) :-
    value_of(23 div (-5), Q), value_of(23 mod (-5), M), [Q,M] == [-5,-2].
division_examples(integer) :-
    value_of(7 // 35, A), value_of(140 // (3+11), B), [A,B] == [0,10].
division_examples(real) :-
    value_of(20.164 / (3.2+11), C), float(C), abs(C - 1.42) < 1.0e-14,
    value_of(float(5 // 3), D), D == 1.0.
magnitude(negative) :-
    value_of(-(1 << 65), N), N == -36893488147419103232,
    value_of(abs(N), A), value_of(sign(N), S), [A,S] == [36893488147419103232,-1].
magnitude(zero) :- value_of(sign(0.0), Z), Z == 0.0.
fraction_parts(split) :-
    value_of(float_integer_part(-7.25), I), value_of(float_fractional_part(-7.25), F),
    [I,F] == [-7.0,-0.25].
rounding(down) :- value_of(round(-2.5000000000000004), R), R == -3.
rounding(tie) :- value_of(round(-2.5), R), R == -2.
rounding(directions) :-
    value_of(floor(-2.75), A), value_of(truncate(-2.75), B), value_of(ceiling(-2.75), C),
    [A,B,C] == [-3,-2,-2].
binary_ties(conversion) :-
    value_of(float(-9007199254740993), A), value_of(float(-9007199254740995), B),
    [A,B] == [-9007199254740992.0,-9007199254740996.0].
binary_ties(addition) :-
    value_of(-9007199254740992.0 + (-1.0), A), value_of(-9007199254740994.0 + (-1.0), B),
    [A,B] == [-9007199254740992.0,-9007199254740996.0].
signed_bits(masked) :-
    value_of(-13 /\ 15, Low), value_of(-16 \/ 5, Set), [Low,Set] == [3,-11].
signed_bits(shifted) :-
    value_of(-17 >> 2, Right), value_of(-9 << 3, Left), [Right,Left] == [-5,-72].
extrema(adjacent) :-
    value_of(min(9007199254740993,9007199254740992), L),
    value_of(max(9007199254740992,9007199254740993), H),
    [L,H] == [9007199254740992,9007199254740993].

% Part 1, 9.3. Exact endpoints and bounded comparisons for transcendental results.
roots(zero) :- value_of(sqrt(0), Z), Z == 0.0.
roots(power) :- value_of(3 ** 4, P), value_of(sqrt(P), R), [P,R] == [81.0,9.0].
angles(origin) :-
    value_of(sin(0), S), value_of(cos(0), C), value_of(tan(0), T), [S,C,T] == [0.0,1.0,0.0].
angles(inverse) :-
    value_of(pi, P), float(P), abs(P - 3.141592653589793) < 1.0e-15,
    value_of(asin(1), A), value_of(acos(-1), B), value_of(atan(1), C),
    abs(A - P/2) < 1.0e-14, abs(B - P) < 1.0e-14, abs(C - P/4) < 1.0e-14.
exp_log(inverse) :-
    value_of(exp(1), E), float(E), abs(E - 2.718281828459045) < 1.0e-14,
    value_of(log(E), L), float(L), abs(L - 1.0) < 1.0e-14.

% Part 1, 7.9 and 7.12. Failure or normal return cannot stand in for an error.
arithmetic_error(Expression, Expected) :-
    catch((value_of(Expression, _), Result = returned), error(Formal,_), Result = caught(Formal)),
    Result == caught(Expected).
unbound_operand(left) :- arithmetic_error(_ + 2, instantiation_error).
unbound_operand(nested) :- arithmetic_error(abs(7 - _), instantiation_error).
bad_operand(compound) :- arithmetic_error(not_a_number(3), type_error(evaluable,not_a_number/1)).
bad_operand(integer) :- arithmetic_error(2.5 rem 2, type_error(integer,2.5)).
bad_operand(float) :- arithmetic_error(2 ^ (-2), type_error(float,2)).
bad_bit_operand(and_error) :- arithmetic_error(foo /\ 1, type_error(evaluable,foo/0)).
bad_bit_operand(or_error) :- arithmetic_error(foo \/ 1, type_error(evaluable,foo/0)).
bad_bit_operand(left_error) :- arithmetic_error(foo << 1, type_error(evaluable,foo/0)).
bad_bit_operand(right_error) :- arithmetic_error(foo >> 1, type_error(evaluable,foo/0)).
float_limits(overflow) :- arithmetic_error((10 ^ 400) - 0.5, evaluation_error(float_overflow)).
float_limits(underflow) :- arithmetic_error(2.0 ** (-1100), evaluation_error(underflow)).
float_limits(undefined) :- arithmetic_error(sqrt(-4), evaluation_error(undefined)).
float_limits(zero_divisor) :- arithmetic_error(3.0 / 0.0, evaluation_error(zero_divisor)).

% Part 1, 7.7 and 7.8. The handler removes the suspended divisor alternatives.
% The separate fallback clause must still be reachable after recovery.
division_redo(X) :-
    catch((quotient(Q), (Q == 3 -> X = first ; X = unexpected)), error(Formal,_),
          (Formal == evaluation_error(zero_divisor), var(Q), X = recovered)).
division_redo(fallback).
nested_unwind(X) :-
    catch(catch(signal(T), unrelated, X = wrong), packet(A,B),
          (var(T), var(A), A == B, (X = copied ; X = retry))).
nested_unwind(outer).
branch_rollback(X) :-
    pick(Y), (X = discarded, fail ; X = rejected, false ; true, var(X), X = Y).
once_scope(X) :- (once(pick(Y)), (X = Y ; X = again) ; X = outside).
then_scope(X) :- pick(Y), (Y == b -> (X = Y ; X = more)).
collected(copies) :-
    findall(pair(K,V,V), pick(K), L),
    L = [pair(a,A,B),pair(a,C,D),pair(b,E,F)],
    var(A), var(C), var(E), A == B, C == D, E == F, A \== C, C \== E, A \== E, var(V), var(K).
witness_groups(X) :-
    bagof(V, group_value(K,V), L),
    ( K-L == left-[a,a,c] -> X = left
    ; K-L == right-[b] -> X = right
    ; X = unexpected
    ).
ticket_redo(X) :- take_ticket(X).
ticket_empty(empty) :- findall(X, take_ticket(X), L), L == [].

% Compare formal errors by identity. Neither ordinary failure nor success counts as a throw.
expect_error(Goal, Expected) :-
    catch((call(Goal), Result = returned), error(Formal,_), Result = caught(Formal)),
    Result == caught(Expected).

% Part 1, 7.10 and 8.11–8.14.
text_input(restored) :-
    current_input(Old), open_fixture('text.in', S, [alias(letters),reposition(true)]),
    ground(S), S \== Old, stream_property(S, alias(letters)), stream_property(S, type(text)),
    set_input(letters), current_input(Current), Current == S, \+ at_end_of_stream,
    peek_char('A'), peek_code(S, 65), get_char(letters, 'A'),
    peek_code(960), peek_char(S, 'π'), stream_property(S, position(P)), ground(P),
    get_code(960), get_char('Z'), at_end_of_stream(S),
    set_stream_position(letters, P), \+ at_end_of_stream,
    get_char('π'), get_code(S, 90), close(letters), current_input(After), After == Old.
text_end(markers) :-
    open_fixture('empty.in', S, []), stream_property(S, eof_action(eof_code)),
    stream_property(S, end_of_stream(at)), peek_char(S, end_of_file), peek_code(S, -1),
    stream_property(S, end_of_stream(at)), stream_property(S, position(At)), ground(At),
    get_char(S, end_of_file), stream_property(S, end_of_stream(past)),
    stream_property(S, position(Past)), ground(Past), get_code(S, -1), read(S, end_of_file),
    set_stream_position(S, At), stream_property(S, end_of_stream(at)),
    set_stream_position(S, Past), at_end_of_stream(S), close(S).
binary_input(replayed) :-
    current_input(Old), open_fixture('bytes.in', S, [type(binary),alias(octets)]),
    stream_property(S, type(binary)), set_input(S), peek_byte(0), get_byte(octets, 0),
    peek_byte(S, 255), stream_property(S, position(P)), ground(P),
    get_byte(255), peek_byte(84), set_stream_position(S, P), get_byte(S, 255),
    get_byte(84), get_byte(116), \+ at_end_of_stream, get_byte(0), at_end_of_stream,
    peek_byte(-1), stream_property(S, end_of_stream(at)), get_byte(-1),
    stream_property(S, end_of_stream(past)), get_byte(S, -1),
    set_input(Old), close(S, [force(false)]).
% Redo undoes bindings but leaves the file advanced. Close on exhaustion.
input_redo(X) :-
    open_fixture('bytes.in', S, [type(binary)]),
    ( get_byte(S, B), B == 0, X = first
    ; get_byte(S, B), B == 255, X = second
    ; close(S), fail
    ).
past_end(text) :-
    open_fixture('empty.in', S, [eof_action(error)]), get_code(S, -1),
    expect_error(get_char(S, _), permission_error(input,past_end_of_stream,S)),
    expect_error(get_code(S, bad), type_error(integer,bad)), close(S).
past_end(binary) :-
    open_fixture('empty.in', S, [type(binary),eof_action(error),alias(octets)]),
    get_byte(S, -1), expect_error(get_byte(octets, _), permission_error(input,past_end_of_stream,octets)),
    expect_error(get_byte(S, 256), type_error(in_byte,256)), close(S, [force(true)]).
append_reset(resumed) :-
    fixture_path('append.out', Path), open(Path, write, W), put_char(W, a), close(W),
    open(Path, read, S, [eof_action(reset)]), get_char(S, a), get_char(S, end_of_file),
    open(Path, append, A), put_char(A, b), close(A),
    get_char(S, b), get_char(S, end_of_file), close(S).

% Check flushed data through a second reader before closing the writer.
text_output(visible) :-
    fixture_path('text.out', Path), current_output(Old), open(Path, write, S, [alias(sink)]),
    set_output(sink), current_output(Current), Current == S, emit_text(S), flush_output,
    open(Path, read, R), get_code(R, 65), get_code(R, 960), get_code(R, 10),
    get_code(R, 90), get_code(R, 10), at_end_of_stream(R), close(R),
    close(sink), current_output(After), After == Old.
binary_output(visible) :-
    fixture_path('bytes.out', Path), current_output(Old), open(Path, write, S, [type(binary)]),
    set_output(S), expect_error(put_char(S, a), permission_error(output,binary_stream,S)),
    emit_bytes(S), flush_output(S), set_output(Old),
    open(Path, read, R, [type(binary)]), get_byte(R, 0), get_byte(R, 255),
    get_byte(R, 84), get_byte(R, 116), get_byte(R, 0), at_end_of_stream(R), close(R), close(S).
term_output(named) :-
    fixture_path('terms.out', Path), current_output(Old), open(Path, write, S),
    set_output(S), emit_terms(S), set_output(Old), close(S).
term_input(ordered) :-
    open_fixture('terms.in', S, []),
    read_term(S, T, [variables(V),variable_names(N),singletons(L)]),
    T = f(B,A,B2,Anon,C), B == B2, V == [B,A,Anon,C],
    N == ['B'=B,'A'=A,'C'=C], L == ['A'=A,'C'=C],
    var(B), var(A), var(Anon), var(C), sort(V, [_,_,_,_]),
    stream_property(S, position(P)), read(S, second), read(S, end_of_file),
    set_stream_position(S, P), read(S, second), close(S).
converted_input(mapped) :-
    current_prolog_flag(char_conversion, Old), char_conversion(s, w), current_char_conversion(s, w),
    set_prolog_flag(char_conversion, on), open_fixture('terms.in', S, []),
    read(S, _), read(S, wecond), close(S),
    char_conversion(s, s), \+ current_char_conversion(s, _), set_prolog_flag(char_conversion, Old).

% A rejected operation must leave the next input or the existing file intact.
input_errors(text) :-
    open_fixture('text.in', S, [alias(chars)]),
    expect_error(get_byte(chars, _), permission_error(input,text_stream,chars)),
    expect_error(get_char(S, bad), type_error(in_character,bad)), get_char(S, 'A'), close(S).
input_errors(binary) :-
    open_fixture('bytes.in', S, [type(binary),alias(raw)]),
    expect_error(peek_char(raw, _), permission_error(input,binary_stream,raw)),
    expect_error(get_byte(S, -2), type_error(in_byte,-2)), get_byte(S, 0), close(S).
invalid_utf8(rejected) :-
    open_fixture('invalid.in', S, []), expect_error(get_code(S, _), representation_error(character)), close(S).
position_errors(unchanged) :-
    open_fixture('text.in', S, [reposition(false),alias(fixed)]),
    stream_property(S, reposition(false)), stream_property(S, position(P)),
    expect_error(set_stream_position(fixed, P), permission_error(reposition,stream,fixed)),
    expect_error(set_stream_position(S, bad), domain_error(stream_position,bad)),
    get_code(S, 65), close(S).
open_errors(protected) :-
    fixture_path('guard.in', Path), expect_error(open(Path, write, bound, []), uninstantiation_error(bound)),
    fixture_path('text.in', Other), open(Other, read, S, [alias(taken)]),
    expect_error(open(Path, write, _, [alias(taken)]), permission_error(open,source_sink,alias(taken))),
    get_char(taken, 'A'), close(S), expect_error(get_char(taken, _), existence_error(stream,taken)),
    open(Path, read, R, [alias(taken)]), R \== S, get_char(taken, s), close(R).

% Part 1, 7.2 and 8.4. Compare the sorted list by identity, without binding its variables.
type_order(ranked) :-
    sorted_terms([box(a),z,1,V,1.0,-7,8.0,-0.5,a,1,V], L),
    L == [V,-0.5,1.0,8.0,-7,1,a,z,box(a)], var(V),
    V @< -0.5, 8.0 @< -7, 1.0 \== 1, 1 @< a, a @< box(a).
number_order(exact) :-
    order_of(A, 18446744073709551616, 18446744073709551617),
    order_of(B, -18446744073709551616, -18446744073709551617),
    order_of(C, 1.0000000000000002, 1.0), order_of(D, 1.0, 1),
    [A,B,C,D] == ['<','>','>','<'].
atom_order(scalars) :-
    char_code(Bmp, 57344), char_code(High, 65536),
    order_of(A, Bmp, High), order_of(B, abc, ab), order_of(C, 'Z', a),
    [A,B,C] == ['<','>','<'], High @> Bmp.
compound_order(arity) :- order_of(O, z(99), a(0,0)), O == (<).
compound_order(name) :- order_of(O, a(z,z), b(a,a)), O == (<).
compound_order(arguments) :-
    order_of(O, t(p(1,9),z), t(p(2,0),a)), O == (<),
    t(p(1,9),z) @< t(p(2,0),a), t(p(2,0),a) @>= t(p(1,9),z),
    order_of(P, t(p(1,9),z), t(p(1,9),a)), P == (>).
variable_order(stable) :-
    sorted_terms([X,Y,X], First), sorted_terms([Y,X,Y], Second),
    First == Second, First = [A,B], A @< B, B @> A,
    (A == X -> B == Y ; A == Y, B == X), var(X), var(Y), X \== Y.
alias_order(distinct) :-
    order_of(O, pair(X,X), pair(X,Y)), (O == (<) ; O == (>)), var(X), var(Y), X \== Y,
    pair(X,X) \== pair(X,Y), \+ (pair(X,X) == pair(X,Y)).
alias_order(equal) :-
    X = Y, order_of(O, pair(X,X), pair(X,Y)), O == (=),
    pair(X,X) == pair(X,Y), X @=< Y, Y @>= X, var(X).
key_order(stable) :-
    sorted_pairs([b-last,a-z,b-first,a-z,a-a], Pairs),
    Pairs == [a-z,a-z,a-a,b-last,b-first].
order_errors(order) :- expect_error(order_of(wrong, a, b), domain_error(order,wrong)).
order_errors(pair) :-
    expect_error(sorted_pairs([a-X,bad], Out), type_error(pair,bad)), var(X), var(Out).

% Part 1, 7.1.6 and 8.5. Sharing within a copy must not connect it to its source.
copy_sharing(fresh) :-
    term_copy(tree(A,pair(B,A),B), T), T = tree(C,pair(D,E),F),
    C == E, D == F, C \== D, C \== A, C \== B, D \== A, D \== B,
    var(C), var(D), C = kept, E == kept, var(A), var(B), var(D), A \== B.
copy_sharing(independent) :-
    term_copy(f(X,X), A), term_copy(f(X,X), B), A \== B,
    A = f(one,one), B = f(two,two), var(X).
copy_rollback(Result) :-
    ( term_copy(pair(X,X), pair(Y,a)), Y == a, var(X), Result = bound
    ; var(Y), var(X), X \== Y, \+ term_copy(pair(X,X), pair(a,b)), var(X), Result = clean
    ).
variable_list(ordered) :-
    Shared = branch(B,A,B), variables_of(t(Shared,C,Shared,A,D), Vars),
    Vars == [B,A,C,D], sort(Vars, [_,_,_,_]), var(A), var(B), var(C), var(D).
term_parts(shared) :-
    T = tree(A,leaf(A),B), functor(T, Name, Arity), Name == tree, Arity == 3,
    arg(2, T, Leaf), Leaf == leaf(A), T =.. Parts, Parts == [tree,A,leaf(A),B],
    Built =.. Parts, Built == T, variables_of(Built, Vars), Vars == [A,B], A \== B.
subsumption(rigid) :-
    covers(pair(X,X), pair(A,A)), \+ covers(pair(X,X), pair(A,B)),
    \+ covers(pair(X,Y), pair(Y,b)), X \== Y, A \== B, var(X), var(Y), var(A), var(B).
occurs_guard(rollback) :-
    (checked_match(pair(A,X), pair(bound,f(X))) -> fail ; var(A), var(X)),
    X = g(Y), \+ checked_match(Y, h(X)), var(Y), checked_match(X, g(ok)), Y == ok.
finite_shape(shared) :-
    T = node(X), is_finite(pair(T,T)), \+ ground(T), X = leaf, ground(T), is_finite(T).

% DotProlog also accepts already cyclic values. Return only ground answer labels to the host.
finite_shape(cycle) :- X = f(Y), Y = g(X), \+ is_finite(X), \+ is_finite(Y).
copy_cycle(caught) :-
    X = node(X), expect_error(term_copy(X, Out), representation_error(cyclic_term)),
    var(Out), term_copy(ok, Out), Out == ok.
throw_cycle(preserved) :-
    catch((throw_loop, Result = returned), loop(T,V), Result = caught),
    Result == caught, T = node(A,Tail), T == Tail, A == V, var(V), \+ acyclic_term(T),
    V = saved, arg(1, Tail, saved).

% Part 1, 8.16. Include every split, empty slice and overlapping match.
atom_splits(X) :-
    join_atom(L, R, 'a😀b'),
    ( L-R == ''-'a😀b' -> X = start
    ; L-R == a-'😀b' -> X = left
    ; L-R == 'a😀'-b -> X = right
    ; L-R == 'a😀b'-'' -> X = end
    ; X = unexpected
    ).
atom_alias(half) :-
    findall(A, join_atom(A, A, '😀a😀a'), L), L == ['😀a'],
    \+ join_atom(B, B, abc), var(B), join_atom('😀', a, Whole), Whole == '😀a'.
atom_slices(overlapping) :-
    findall(B-L-A, slice_atom(ababa, B, L, A, aba), Matches),
    Matches == [0-3-2,2-3-0].
atom_slices(empty) :-
    findall(B-A, slice_atom('a😀', B, 0, A, ''), Ends), Ends == [0-2,1-1,2-0].
atom_slices(scalars) :-
    findall(B-C-A, slice_atom('a😀a', B, 1, A, C), All),
    All == [0-a-2,1-'😀'-1,2-a-0], \+ slice_atom('a😀a', 2, 2, _, _).
atom_roundtrip(codes) :-
    codes_of('a😀a', [A|Tail]), A == 97, Tail == [128512,97],
    codes_of(T, [97,128512,97]), T == 'a😀a', atom_length(T, 3), char_code('😀', 128512).
atom_roundtrip(chars) :-
    chars_of('a😀a', [C,'😀',C]), C == a, chars_of('a😀a', [a|Tail]), Tail == ['😀',a],
    chars_of(T, [a,'😀',a]), T == 'a😀a', atom_length('', 0).
atom_errors(surrogate) :-
    expect_error(codes_of(_, [97,55296]), representation_error(character_code)).
atom_errors(partial) :-
    expect_error(codes_of(_, [97|T]), instantiation_error), var(T).
atom_errors(character) :-
    expect_error(chars_of(ab, [X,too_long]), type_error(character,too_long)), var(X).
atom_errors(offset) :-
    expect_error(slice_atom(ab, -1, _, _, _), domain_error(not_less_than_zero,-1)).

% Database terms cross into the provider. Compare the returned clauses here.
db_order(X) :-
    db_add(queue_row(same)), db_add(queue_row(same)),
    db_front(queue_row(first)), db_add(queue_row(last)),
    db_read(queue_row(X), true).

rule_sharing(linked) :-
    db_add((paired(A,A) :- local(A))), var(A), A = changed,
    db_read(paired(X,Y), Body), var(X), X == Y, Body == local(X),
    db_call(paired(source,source)), \+ db_call(paired(client,client)).
rule_sharing(fresh) :-
    db_read(paired(X,_), First), db_read(paired(Y,_), Second),
    var(X), var(Y), X \== Y, First == local(X), Second == local(Y),
    db_take((paired(U,V) :- Saved)), var(U), U == V, Saved == local(U),
    \+ db_read(paired(_,_),_).

variable_rule(converted) :-
    db_add((run_action(G) :- G)), var(G),
    db_read(run_action(X), Body), var(X), Body == call(behavior_source:X),
    db_call(run_action(true)), \+ db_call(run_action(fail)),
    db_take((run_action(Y) :- Removed)), var(Y), Removed == call(behavior_source:Y).

bad_heads(unbound) :-
    expect_error(db_add((Head :- true)), instantiation_error), var(Head).
bad_heads(number) :-
    expect_error(db_add((42 :- true)), type_error(callable,42)).
bad_bodies(nested) :-
    Bad = (true,4),
    expect_error(db_front((bad_rule :- Bad)), type_error(callable,Bad)),
    \+ db_known(bad_rule/0).
bad_bodies(alternative) :-
    Bad = (fail ; (true,4)),
    expect_error(db_front((bad_rule :- Bad)), type_error(callable,Bad)),
    \+ db_known(bad_rule/0).

% An open enumeration retains its original clauses, including a removed one.
clause_view(X) :-
    db_read(view_row(X),true),
    (X == start -> db_take(view_row(removed)), db_add(view_row(added)) ; true).
clause_after(X) :- db_read(view_row(X),true).

% Redo of retract/1 must never erase the replacement definition.
retract_view(X) :-
    db_take(active_row(X)),
    (X == one -> db_drop(active_row/1), db_add(active_row(new)) ; true).
retract_after(X) :- db_call(active_row(X)).

selective_clear(unbound) :-
    db_add(record_row(a,a)), db_add(record_row(a,b)), db_add(record_row(b,b)),
    db_clear(record_row(V,V)), var(V).
selective_clear(survivor) :-
    findall(A-B, db_call(record_row(A,B)), Rows), Rows == [a-b].
db_lifetime(absent) :-
    db_clear(record_row(_,_)), db_known(record_row/2),
    \+ db_call(record_row(_,_)), db_drop(record_row/2),
    \+ db_known(record_row/2), \+ db_read(record_row(_,_),_).
db_lifetime(restored) :-
    db_add(record_row(back,again)), db_known(record_row/2),
    db_call(record_row(back,again)).

% Local, imported, private and static procedures have different permissions.
procedure_scope(hidden) :-
    db_known(view_row/1), \+ current_predicate(view_row/1),
    db_known(local/1), local(client).
procedure_scope(public) :-
    current_predicate(pick/1), db_known(pick/1),
    findall(X, clause(behavior_source:pick(X),true), Values), Values == [a,a,b].
import_boundary(protected) :-
    expect_error(clause(pick(_),_), permission_error(access,implicit,pick/1)),
    expect_error(assertz(pick(extra)), permission_error(modify,implicit,pick/1)),
    findall(X, pick(X), Values), Values == [a,a,b].
private_controls(call) :-
    expect_error(db_read(call(_),_), permission_error(access,private_procedure,call/1)).
private_controls(choice) :-
    expect_error(db_read((_ ; _),_), permission_error(access,private_procedure,(;)/2)).
static_controls(call) :-
    expect_error(db_front((call(_) :- true)), permission_error(modify,static_procedure,call/1)).
static_controls(choice) :-
    expect_error(db_front(((_ ; _) :- true)), permission_error(modify,static_procedure,(;)/2)).
static_controls(conjunction) :-
    expect_error(db_front(((_,_) :- true)), permission_error(modify,static_procedure,(',')/2)).
static_retract(denied) :-
    expect_error(db_take(pick(_)), permission_error(modify,static_procedure,pick/1)),
    findall(X, pick(X), Values), Values == [a,a,b].

unknown_policy(error) :-
    expect_error(db_call(absent_row(a)), existence_error(procedure,behavior_source:absent_row/1)).
unknown_policy(fail) :-
    db_unknown(fail), \+ db_call(absent_row(a)),
    current_prolog_flag(unknown,error).
unknown_policy(restored) :-
    db_unknown(error),
    expect_error(db_call(absent_row(a)), existence_error(procedure,behavior_source:absent_row/1)).

% Check the entire term before any subgoal, including the first write.
call_validation(sequence) :-
    Goal = (write(3),3), expect_error(db_call(Goal), type_error(callable,behavior_source:Goal)).
call_validation(branch) :-
    Goal = (true ; (fail,4)), expect_error(db_call(Goal), type_error(callable,behavior_source:Goal)).

% The condition is opaque to cut. A cut in the then branch reaches the caller.
condition_cut(X) :- ((pick(_), !, fail -> X = wrong ; X = fallback) ; X = outside).
condition_cut(corrected) :- pick(b), (((! -> fail), true) ; true).
then_cut(X) :- (pick(Y) -> !, (X = Y ; X = again) ; X = wrong).
then_cut(outside).
repeat_steps(X) :-
    catch((repeat, (db_take(step_row(X)) -> true ; throw(no_more_steps))),
          no_more_steps, X = stop).
meta_choice(X) :- db_call((pick(X), call(!))).
meta_choice(outside).

% A syntax error leaves the stream state unspecified. Recover on a fresh stream.
malformed_term(recovered) :-
    open_fixture('malformed.in', S, []),
    catch((V = bound, read_term(S, T, []), fail), error(syntax_error(Why), _),
          (nonvar(Why), var(V), var(T))),
    close(S), fresh_term.
incomplete_term(recovered) :-
    open_fixture('incomplete.in', S, []),
    catch((read(S, T), fail), error(syntax_error(Why), _), (nonvar(Why), var(T))),
    close(S), fresh_term.
fresh_term :- open_fixture('terms.in', S, []), read(S, f(A,B,A,_,_)), A \== B, close(S).

bad_number(Kind) :-
    (Kind = chars ; Kind = codes),
    catch((number_input(Kind, N), fail), error(Formal, _),
          (Formal == syntax_error(illegal_number), var(N))),
    number_codes(N, [52,50]), N == 42.
bad_status(unbound) :-
    catch((stop_with(V), fail), error(Formal, _), (Formal == instantiation_error, var(V))).
bad_status(atom) :-
    catch((stop_with(bad), fail), error(Formal, _), Formal == type_error(integer,bad)).
bad_status(float) :-
    catch((stop_with(1.0), fail), error(Formal, _), Formal == type_error(integer,1.0)).

host_effect(Name, Result) :-
    catch((V = bound, host_operation(Name), Result = ok), error(Formal, _),
          (var(V), (Formal == resource_error(memory) -> Result = memory
                  ; Formal == system_error -> Result = system
                  ; Result = unexpected))).

% Halt must bypass the handler, the continuation and the pending alternative.
stop_test(Name) :-
    write(Name), nl,
    (catch(stop_now(Name), _, write(caught)), write(continued) ; write(fallback)).

% A witness selects an ordered subsequence, potentially skipping several items.
sublist_bag(X) :-
    bagof(V, subsequence_item(K,V), Bag),
    ( K-Bag == a-[red,blue,red] -> X = a
    ; K-Bag == b-[two,one,one] -> X = b
    ; X = unexpected
    ).
sublist_set(X) :-
    setof(V, subsequence_item(K,V), Set),
    ( K-Set == a-[blue,red] -> X = a
    ; K-Set == b-[one,two] -> X = b
    ; X = unexpected
    ).

% Cor.3 8.10.3.4, example 20. The quantified variables are copied independently.
qualified_set(copied) :-
    setof(X, pair(U,V)^set_member(X,[V,U,f(U),f(V)]), [a,b,f(b),f(a)]),
    var(U), var(V), U \== V.
unqualified_set(shared) :-
    \+ setof(X, set_member(X,[V,U,f(U),f(V)]), [a,b,f(b),f(a)]),
    setof(Y, set_member(Y,[V,U,f(U),f(V)]), [A,B,C,D]),
    var(A), var(B), A \== B, C == f(A), D == f(B),
    (A == U, B == V ; A == V, B == U).

bar_forms(parsed) :-
    open_fixture('bar.in', S, []),
    read(S, List), read(S, Bar), read(S, Code), read(S, End), close(S),
    List == '.'(left, '.'('|', right)), Bar == ('|'), Code == 124, End == end_of_file.

float_type(computed) :- arithmetic_error(floor(7-2), type_error(float,5)).
float_type(large) :- arithmetic_error(truncate(2^80), type_error(float,1208925819614629174706176)).
float_type(valid) :- value_of(floor(5.25), N), N == 5.
code_errors(element) :- expect_error(codes_of(_, [97,bad]), type_error(integer,bad)).
code_errors(tail) :- expect_error(codes_of(_, [97|end]), type_error(list,[97|end])).
code_errors(range) :- expect_error(codes_of(_, [1114112]), representation_error(character_code)).

arity_limit(maximum) :-
    current_prolog_flag(max_arity, Max), Max == 255, make_term(T, edge, Max),
    arg(1, T, First), arg(Max, T, Last), var(First), var(Last), First \== Last,
    First = start, Last = finish, make_term(T, F, N), F == edge, N == Max.
arity_limit(next) :-
    current_prolog_flag(max_arity, Max), TooMany is Max+1,
    expect_error(make_term(T, edge, TooMany), representation_error(max_arity)), var(T).
arity_limit(large) :-
    expect_error(make_term(T, edge, 18446744073709551616), representation_error(max_arity)), var(T).

date_flag(rejected) :-
    expect_error(set_flag(date, 'July 1988'), domain_error(prolog_flag,date)),
    expect_error(current_prolog_flag(date, _), domain_error(prolog_flag,date)),
    \+ (current_prolog_flag(Name, _), Name == date).

% Equal variable occurrences constrain both positions even across a module call.
alias_difference(distinct) :-
    different_terms(pair(A,A), pair(red,blue)), var(A), A = free.
alias_difference(unifiable) :-
    \+ different_terms(pair(A,A), pair(red,red)), var(A),
    \+ different_terms(pair(A,B), pair(red,blue)), var(A), var(B), A \== B.

% A first success rules out negation without asking for the throwing alternative.
negated_probe(wrong) :- \+ probe_answer(_).
negated_probe(short) :- \+ \+ probe_answer(X), var(X).
negated_probe(propagated) :-
    catch((\+ probe_answer(missing), fail), Ball, Ball == probe_redo).
:- end_body(behavior_client).
