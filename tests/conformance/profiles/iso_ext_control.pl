choose(X) :- ('*->'((X=a ; X=b),true) ; X=other).
verify :- findall(X, choose(X), Xs), Xs == [a,b].
