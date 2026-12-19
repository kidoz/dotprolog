% Run each named predicate on a fresh VM and a fresh direct IL engine.
% The host observes X and Y, each write, the exception ball, and the final journal.
:- dynamic(journal/1).

colour(red).
colour(red).
colour(blue).

ordered(X, Y) :- colour(X), Y = shade(X).
product(X, Y) :- (X = a ; X = b), (Y = 1 ; Y = 2).
rollback(X, Y) :- (X = stale, Y = bad, fail ; Y = clean).
alias(X, Y) :- X = Y.
distinct(X, Y) :- var(X), var(Y).
nested(pair(A,B), pair(B,A)).
nested(pair(A,A), pair(A,_)).
open_tail([a,b|T], T).
copied(X, Y) :- X = pair(A,A), copy_term(X, Y).
typed(1, 1.0).
typed('1', 1).
typed('f(a)', f(a)).
wide(X, Y) :- X is 1 << 80, Y is X + 1.

cut_first(X, Y) :- colour(X), !, (Y = one ; Y = two).
cut_first(wrong, wrong).
opaque(X, Y) :- colour(X), call(!), Y = kept.
opaque(last, outside).
committed(X, Y) :- (colour(X) -> (Y = then ; Y = more) ; Y = wrong).
negative(X, Y) :- \+ (X = leaked, fail), Y = clean.
none(_, _) :- fail.

throw_first(_, _) :- throw(packet(A,A)).
throw_late(first, ok).
throw_late(_, _) :- throw(late(42)).
throw_late(wrong, wrong).
zero_on_redo(X, Y) :- (X = 2 ; X = 0 ; X = 1), Y is 8 // X.
recovery(X, Y) :- catch((X = discarded, throw(problem)), problem, (Y = a ; Y = b)).
bad_argument(X, Y) :- X = bound, Y is X + 1.

output_redo(X, Y) :- colour(X), write(X), Y = ok.
output_redo(_, _) :- write(done), fail.
failed_effect(_, _) :- write(failed), assertz(journal(saved)), fail.
throw_effect(_, _) :- assertz(journal(before)), write(raising), throw(stop).
journal_order(X, Y) :- colour(X), assertz(journal(X)), Y = added.
journal_order(last, front) :- asserta(journal(front)).
snapshot(X, Y) :-
    assertz(journal(old)), assertz(journal(next)),
    journal(X),
    (X == old -> retract(journal(next)), assertz(journal(new)) ; true),
    Y = visible.
input_redo(X, Y) :- (Y = one ; Y = two ; Y = three), read_term(user_input, X, []).
