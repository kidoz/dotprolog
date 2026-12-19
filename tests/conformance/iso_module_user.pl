% The explicit user interface precedes both kinds of user text.
:- module(user).
:- export([verify_user/0, entry/1]).
:- end_module(user).
:- module(archive).
:- export(entry/1).
:- end_module(archive).

entry(implicit).
:- body(archive).
entry(stored).
:- end_body(archive).
:- body(user).
entry(explicit).
verify_user :-
    findall(X, entry(X), [implicit,explicit]),
    findall(Y, user:entry(Y), [implicit,explicit]),
    findall(Z, archive:entry(Z), [stored]),
    findall(A, clause(user:entry(A), true), [implicit,explicit]),
    findall(B, clause(archive:entry(B), true), [stored]),
    predicate_property(user:entry(_), defined_in(user)),
    predicate_property(archive:entry(_), defined_in(archive)).
:- end_body(user).
