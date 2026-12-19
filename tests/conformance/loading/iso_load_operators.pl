:- op(650, xfy, links).
right(a links b links c).
:- op(650, yfx, 'links').
left(a links b links c).
:- op(0, yfx, 'links').

verify :-
    right(R), R == links(a,links(b,c)),
    left(L), L == links(links(a,b),c),
    \+ current_op(_, _, links).
