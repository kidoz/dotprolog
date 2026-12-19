'*->'(1, first).
'*->'(1, second).
direct(X) :- (fail ; '*->'(1, X) ; X = other).
meta(X) :- G = ('*->'(1, X) ; X = other), call(G).
user_soft_cut :-
    findall(X,direct(X),[first,second,other]),
    findall(X,meta(X),[first,second,other]).
