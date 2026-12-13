% ISO Part 2 section 7.3. A user atom can contain the same characters as a compiled key.
:- module(ledger).
:- export(entry/1).
:- end_module(ledger).
:- module(retrieval_client).
:- export(verify/0).
:- end_module(retrieval_client).
:- body(ledger).
entry(first).
entry(second).
local(X) :- entry(X).
empty :- fail.
:- end_body(ledger).
:- body(user).
'\x1f\Mledger\x1f\empty'.
:- dynamic('\x1f\Mledger\x1f\entry'/1).
'\x1f\Mledger\x1f\entry'(own).
:- end_body(user).
:- body(retrieval_client).
:- import(ledger).
verify :-
    findall(A, current_predicate(entry/A), [1]),
    \+ current_predicate(local/1),
    findall(X, clause(ledger:entry(X),true), [first,second]),
    clause(retrieval_client:ledger:local(Y), entry(Z)), var(Y), Y == Z,
    catch((clause(entry(_), _), fail), error(permission_error(access, implicit, entry/1), _), true),
    catch((clause(ledger:42, _), fail), error(type_error(callable, ledger:42), _), true),
    Bad = retrieval_client:ledger:42, Goal = clause(Bad, _),
    catch((call(Goal), fail), error(type_error(callable, Culprit), _), true), Culprit == Bad,
    catch((clause(ledger:_, _), fail), error(instantiation_error, _), true),
    catch((clause(ledger:entry(_), 4), fail), error(type_error(callable, 4), _), true),
    catch((current_predicate(ledger:entry/(-1)), fail), error(type_error(predicate_indicator, entry/(-1)), _), true),
    \+ current_predicate(ledger:write/1),
    Loop = user:ledger:Loop,
    catch((clause(Loop,_), fail), error(representation_error(cyclic_term), _), true),
    catch((current_predicate(Loop), fail), error(representation_error(cyclic_term), _), true),
    Flag = '\x1f\Mledger\x1f\empty',
    user:call(Flag), \+ ledger:empty,
    findall(A0, current_predicate(user:Flag/A0), [0]),
    Name = '\x1f\Mledger\x1f\entry',
    Head =.. [Name, V],
    findall(N, user:current_predicate(Name/N), [1]),
    findall(V, clause(user:Head, true), [own]),
    findall(V, user:call(Head), [own]),
    assertz(user:'\x1f\Mledger\x1f\entry'(added)),
    findall(V, user:clause(Head, true), [own,added]),
    findall(T, ledger:entry(T), [first,second]),
    retract(user:'\x1f\Mledger\x1f\entry'(own)),
    abolish(user:Name/1),
    \+ current_predicate(user:Name/1),
    \+ clause(user:Head, _),
    findall(S, clause(ledger:entry(S),true), [first,second]).
:- end_body(retrieval_client).
