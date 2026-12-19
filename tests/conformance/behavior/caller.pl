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

% Part 1, 7.10 and 8.11–8.14. A failed operation or a normal return is not an exception.
stream_error(Goal, Expected) :-
    catch((call(Goal), Result = returned), error(Formal,_), Result = caught(Formal)),
    Result == caught(Expected).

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
    stream_error(get_char(S, _), permission_error(input,past_end_of_stream,S)),
    stream_error(get_code(S, bad), type_error(integer,bad)), close(S).
past_end(binary) :-
    open_fixture('empty.in', S, [type(binary),eof_action(error),alias(octets)]),
    get_byte(S, -1), stream_error(get_byte(octets, _), permission_error(input,past_end_of_stream,octets)),
    stream_error(get_byte(S, 256), type_error(in_byte,256)), close(S, [force(true)]).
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
    set_output(S), stream_error(put_char(S, a), permission_error(output,binary_stream,S)),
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
    stream_error(get_byte(chars, _), permission_error(input,text_stream,chars)),
    stream_error(get_char(S, bad), type_error(in_character,bad)), get_char(S, 'A'), close(S).
input_errors(binary) :-
    open_fixture('bytes.in', S, [type(binary),alias(raw)]),
    stream_error(peek_char(raw, _), permission_error(input,binary_stream,raw)),
    stream_error(get_byte(S, -2), type_error(in_byte,-2)), get_byte(S, 0), close(S).
invalid_utf8(rejected) :-
    open_fixture('invalid.in', S, []), stream_error(get_code(S, _), representation_error(character)), close(S).
position_errors(unchanged) :-
    open_fixture('text.in', S, [reposition(false),alias(fixed)]),
    stream_property(S, reposition(false)), stream_property(S, position(P)),
    stream_error(set_stream_position(fixed, P), permission_error(reposition,stream,fixed)),
    stream_error(set_stream_position(S, bad), domain_error(stream_position,bad)),
    get_code(S, 65), close(S).
open_errors(protected) :-
    fixture_path('guard.in', Path), stream_error(open(Path, write, bound, []), uninstantiation_error(bound)),
    fixture_path('text.in', Other), open(Other, read, S, [alias(taken)]),
    stream_error(open(Path, write, _, [alias(taken)]), permission_error(open,source_sink,alias(taken))),
    get_char(taken, 'A'), close(S), stream_error(get_char(taken, _), existence_error(stream,taken)),
    open(Path, read, R, [alias(taken)]), R \== S, get_char(taken, s), close(R).
:- end_body(behavior_client).
