% A local definition keeps its own alternatives, including on a meta-call.
between(1,2,local).
between(1,2,local).
'*->'(tag,left).
'*->'(tag,right).

verify(_) :-
    findall(X, between(1,2,X), Direct), Direct == [local,local],
    G =.. [between,1,2,X],
    findall(X, call(G), Indirect), Indirect == Direct,
    findall(X, ('*->'(tag,X) ; X = rest), Choices),
    Choices == [left,right,rest],
    H = ('*->'(tag,X) ; X = rest),
    findall(X, call(H), More), More == Choices.
