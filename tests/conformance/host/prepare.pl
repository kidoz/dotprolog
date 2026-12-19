:- ensure_loaded('../loading/lib/first.pl').
:- ensure_loaded('../loading/lib/nested/second.pl').
:- ensure_loaded('../loading/lib/./first.pl').
:- discontiguous(mark/1).
:- multifile(empty/1).
:- dynamic(event/1).
:- initialization((mark(last), assertz(event(ready)))).
mark(first).
another.
mark(last).
:- initialization(assertz(event(started))).

prepare_files :-
    findall(X,part(X),Parts), Parts == [one,shared,shared,two],
    findall(X,mark(X),Marks), Marks == [first,last],
    findall(X,event(X),Events), Events == [ready,started],
    current_predicate(empty/1), \+ empty(_).
