% Declared procedures exist even when their first clause has yet to be supplied.
:- dynamic([queue/1, empty_queue/1]).
:- multifile([fragment/1, empty_fragment/1]).
:- discontiguous([queue/1, fragment/1, empty_piece/1]).
queue(first).
fragment(a).
queue(last).
fragment(b).

verify :-
    current_predicate(empty_queue/1), \+ empty_queue(_),
    current_predicate(empty_fragment/1), \+ empty_fragment(_),
    current_predicate(empty_piece/1), \+ empty_piece(_),
    findall(X, queue(X), Queue), Queue == [first,last],
    findall(X, fragment(X), Parts), Parts == [a,b],
    assertz(empty_queue(inserted)),
    findall(X, empty_queue(X), Added), Added == [inserted].
