% ISO/IEC 13211-2 6.5.2 and 7.4. The same predicate name has different
% answers in the caller, the head's module and an explicitly named module.
:- module(caller).
:- export(verify/0).
:- end_module(caller).
:- module(store).
:- end_module(store).

:- body(store).
:- dynamic(entry/1).
:- dynamic(invoke/1).
:- dynamic(check/2).
:- dynamic(shared/1).
origin(stored).
:- end_body(store).

origin(global).

:- body(caller).
origin(first).
origin(second).
verify :-
    assertz(store:(entry(X) :- origin(X))),
    asserta((store:entry(Y) :- origin(Y))),
    findall(A, store:entry(A), [first,second,stored]),
    clause(store:entry(B), Body), Body == caller:origin(B), var(B),
    retract((store:entry(C) :- Removed)), Removed == caller:origin(C), var(C),
    findall(D, store:entry(D), [stored]),
    Rule = (store:entry(E) :- (origin(E), ! ; user:origin(E))),
    call(asserta(Rule)),
    findall(F, store:entry(F), [first]),
    clause(store:entry(G), Controls), Controls == (caller:origin(G), ! ; user:origin(G)),
    assertz((store:invoke(Goal) :- Goal)),
    clause(store:invoke(V), Invocation), Invocation == call(caller:V),
    findall(H, store:invoke(origin(H)), [first,second]),
    asserta((store:entry(I) :- store:origin(I))),
    clause(store:entry(J), Local), Local == origin(J),
    assertz((store:check(P, Ball) :- user:(P -> throw(Ball)))),
    clause(store:check(Q, Error), Conditional), Conditional == (call(user:Q) -> throw(Error)),
    catch((store:check(origin(global), caught), fail), caught, true),
    Shared = (origin(K), true),
    assertz((store:shared(K) :- (user:Shared ; store:Shared))),
    findall(L, store:shared(L), [global,stored]).
:- end_body(caller).
