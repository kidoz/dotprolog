% Two load paths reach the same file. Distinct files contribute clauses in order.
:- ensure_loaded('lib/first.pl').
:- ensure_loaded('lib/nested/second.pl').
:- ensure_loaded('./lib/first.pl').

verify :-
    findall(X, part(X), Parts), Parts == [one,shared,shared,two].
