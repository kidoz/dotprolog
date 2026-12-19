% Each inclusion splices the text at that point, including repeated sources.
:- discontiguous(piece/1).
piece(start).
:- include('lib/nested/middle.pl').
piece(between).
:- include('./lib/leaf.pl').
piece(end).

verify :-
    findall(X, piece(X), Pieces),
    Pieces == [start,open,leaf,close,between,leaf,end].
