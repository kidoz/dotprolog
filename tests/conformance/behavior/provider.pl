:- body(behavior_source).
:- dynamic(item/1).

pick(a).
pick(a).
pick(b).

late(first).
late(_) :- throw(retry).
late(unreachable).

invalid :- 42.
guarded :- fail, 42.

item(first).
item(old).
current_item(X) :- item(X).
change :- retract(item(old)), assertz(item(new)).

imported(X) :- local(X).
local(source).

token(red) --> [t].
token(blue) --> [t].
token(red) --> [t].

% The arithmetic expression crosses the module boundary as data.
value_of(Expression, Value) :- Value is Expression.

divisor(4).
divisor(0).
divisor(2).
quotient(Q) :- divisor(D), Q is 12 // D.

signal(T) :- T = bound, throw(packet(V,V)).
signal(unreachable).

group_value(left, a).
group_value(right, b).
group_value(left, a).
group_value(left, c).

:- dynamic(ticket/1).
ticket(red).
ticket(red).
ticket(blue).
take_ticket(X) :- retract(ticket(X)).

% The host supplies a private directory for this caller/provider combination.
fixture_path(Name, Path) :- atom_concat('__FILES__/', Name, Path).
open_fixture(Name, S, Options) :- fixture_path(Name, Path), open(Path, read, S, Options).

emit_text(S) :- put_char('A'), put_code(S, 960), nl, put_code(90), nl(S).
emit_bytes(S) :- put_byte(0), put_byte(S, 255), put_byte(84), put_byte(S, 116), put_byte(0).
emit_terms(S) :-
    write('a b'), put_char(S, '|'), writeq(S, 'a b'), put_char('|'), write_canonical([1]), nl,
    write_term(S, f(V,V,'$VAR'(27)), [variable_names(['X'=V,'Y'=V]),numbervars(true),quoted(true)]).

% Keep built-in calls across the module boundary from their input and expected results.
order_of(Order, Left, Right) :- compare(Order, Left, Right).
sorted_terms(Input, Output) :- sort(Input, Output).
sorted_pairs(Input, Output) :- keysort(Input, Output).
term_copy(Term, Copy) :- copy_term(Term, Copy).
variables_of(Term, Vars) :- term_variables(Term, Vars).
checked_match(Left, Right) :- unify_with_occurs_check(Left, Right).
covers(General, Specific) :- subsumes_term(General, Specific).
is_finite(Term) :- acyclic_term(Term).
throw_loop :- T = node(V,T), throw(loop(T,V)).
join_atom(Left, Right, Whole) :- atom_concat(Left, Right, Whole).
slice_atom(Whole, Before, Length, After, Part) :- sub_atom(Whole, Before, Length, After, Part).
codes_of(Atom, Codes) :- atom_codes(Atom, Codes).
chars_of(Atom, Chars) :- atom_chars(Atom, Chars).

% Database operations use the provider's context even across execution paths.
db_front(Term) :- asserta(Term).
db_add(Term) :- assertz(Term).
db_read(Head, Body) :- clause(Head, Body).
db_take(Term) :- retract(Term).
db_clear(Head) :- retractall(Head).
db_drop(Indicator) :- abolish(Indicator).
db_known(Indicator) :- current_predicate(Indicator).
db_call(Goal) :- call(Goal).
db_unknown(Value) :- set_prolog_flag(unknown, Value).

:- dynamic([view_row/1, active_row/1, step_row/1]).
view_row(start).
view_row(removed).
view_row(kept).
active_row(one).
active_row(two).
active_row(two).
step_row(red).
step_row(blue).

number_input(chars, N) :- number_chars(N, ['1', e, '+']).
number_input(codes, N) :- number_codes(N, [49,46,50,120]).
stop_with(Status) :- halt(Status).

% Both workloads terminate even if the configured bound is ignored.
host_operation(heap_bound) :- functor(A, f, 255), functor(B, g, 255), A \== B.
host_operation(choice_bound) :- pending_choices(24).
host_operation(input_fault) :- get_char(user_input, x).
host_operation(output_fault) :- put_char(user_output, y).
pending_choices(0).
pending_choices(N) :- N > 0, (true ; fail), M is N - 1, pending_choices(M).

stop_now(stop_zero) :- halt.
stop_now(stop_status) :- stop_with(37).

% Deliberately interleave witnesses and repeat a value within each group.
subsequence_item(a, red).
subsequence_item(b, two).
subsequence_item(a, blue).
subsequence_item(b, one).
subsequence_item(a, red).
subsequence_item(b, one).

set_member(X, [X|_]).
set_member(X, [_|Xs]) :- set_member(X, Xs).
make_term(Term, Name, Arity) :- functor(Term, Name, Arity).
set_flag(Flag, Value) :- set_prolog_flag(Flag, Value).
different_terms(Left, Right) :- Left \= Right.
probe_answer(first).
probe_answer(_) :- throw(probe_redo).
:- end_body(behavior_source).
