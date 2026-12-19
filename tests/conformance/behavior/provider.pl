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
:- end_body(behavior_source).
