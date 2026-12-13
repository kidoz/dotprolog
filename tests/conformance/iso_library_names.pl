% Public library names can denote distinct source procedures in each module.
:- module(local_lists).
:- export([early_local/0, length/2, reverse/2, member//0]).
:- end_module(local_lists).
:- module(list_client).
:- export(verify/0).
:- end_module(list_client).
:- module(list_observer).
:- export(verify/0).
:- end_module(list_observer).

:- body(local_lists).
early_local :- member([local], []).
length([], zero).
length([_|Xs], next(N)) :- length(Xs, N).
reverse([X,Y], swapped(Y,X)).
:- end_body(local_lists).
:- body(local_lists).
member --> [local].
:- end_body(local_lists).

:- body(list_client).
early_import :- length([x], next(zero)).
:- end_body(list_client).
:- body(list_client).
:- import(local_lists).
:- dynamic(last//0).
last --> [initial].
verify :-
    early_import,
    call(length([x,y], next(next(zero)))),
    reverse([x,y], swapped(y,x)),
    phrase(member, [local]),
    predicate_property(length(_,_), defined_in(local_lists)),
    predicate_property(member(_,_), imported_from(local_lists)),
    phrase(last, [initial]),
    assertz((last --> [extra])),
    phrase(last, [extra]).
:- end_body(list_client).

% No imports here. Modern uses the bundled library and keeps the local closure.
:- body(list_observer).
good(a).
verify :-
    maplist(good, [a]),
    reverse([a,b], [b,a]),
    length([a], 1),
    member(a, [a]),
    last([a], a).
:- end_body(list_observer).

:- import(local_lists, reverse/2).
verify_library_names :-
    list_client:verify,
    local_lists:early_local,
    local_lists:length([], zero),
    reverse([a,b], swapped(b,a)),
    call(reverse([a,b], swapped(b,a))),
    predicate_property(reverse(_,_), defined_in(local_lists)).
