% Part 2 section 6.5. The module and goal can both be unknown at conversion time.
:- module(route_store).
:- end_module(route_store).
:- module(route_client).
:- export(verify/0).
:- end_module(route_client).

:- body(route_store).
:- dynamic(loaded/2).
:- dynamic(added/2).
:- dynamic(added_cut/2).
:- dynamic(shared/3).
:- dynamic(local_added/1).
route(M, G) :- M:G.
loaded(M, G) :- M:(G, !).
local(G) :- G.
same(X) :- route_store:pick(X).
first(M, X) :- (X = one ; X = two), M:(true, !).
first(_, fallback).
pick(stored).
:- end_body(route_store).

:- body(route_client).
pick(first).
pick(second).
verify :-
    check_source,
    check_asserted,
    check_sharing.

check_source :-
    clause(route_store:route(M, G), B), B == call(M:G), var(M), var(G),
    findall(X, route_store:route(route_client, pick(X)), [first,second]),
    clause(route_store:local(L), Local), Local == call(route_store:L),
    findall(Y, (L = pick(Y), call(Local)), [stored]),
    clause(route_store:same(Z), Same), Same == pick(Z),
    clause(route_store:loaded(N, H), Body), Body == (call(N:H), !),
    findall(V, route_store:loaded(route_client, pick(V)), [first]),
    findall(W, route_store:first(route_client, W), [one]),
    retract((route_store:loaded(A, P) :- Removed)), Removed == (call(A:P), !),
    \+ clause(route_store:loaded(_, _), _).

check_asserted :-
    assertz((route_store:added(M, G) :- M:G)),
    clause(route_store:added(N, H), Body), Body == call(N:H), var(N), var(H),
    findall(X, route_store:added(route_client, pick(X)), [first,second]),
    findall(Y, route_store:added(route_store, pick(Y)), [stored]),
    catch((route_store:added(_, pick(_)), fail), error(instantiation_error, _), true),
    catch((route_store:added(42, pick(_)), fail), error(type_error(atom, 42), _), true),
    catch((route_store:added(no_route, pick(_)), fail), error(existence_error(module, no_route), _), true),
    retract((route_store:added(A, P) :- Removed)), Removed == call(A:P),
    assertz(route_store:(local_added(Q) :- Q)),
    clause(route_store:local_added(R), Local), Local == call(route_store:R),
    findall(Z, route_store:local_added(pick(Z)), [stored]),
    Rule = (route_store:added_cut(U, V) :- U:(V, !)),
    call(asserta(Rule)),
    findall(W, route_store:added_cut(route_client, pick(W)), [first]),
    retract((route_store:added_cut(C, D) :- Controls)), Controls == (call(C:D), !).

check_sharing :-
    Pair = (Goal, true),
    assertz((route_store:shared(A, B, Goal) :- (A:Pair ; B:Pair))),
    clause(route_store:shared(M, N, G), Body),
    Body == ((call(M:G), true) ; (call(N:G), true)),
    findall(X, route_store:shared(route_client, route_store, pick(X)), [first,second,stored]).
:- end_body(route_client).
