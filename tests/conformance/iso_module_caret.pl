:- module(carets).
:- export((^)/2).
:- end_module(carets).
:- module(caller).
:- export(verify/0).
:- end_module(caller).
:- body(carets).
'^'(tag, payload).
'^'(data, '$payload').
:- end_body(carets).
:- body(caller).
:- import(carets, (^)/2).
payload :- fail.
row(a,1).
row(b,2).
verify :-
    tag^payload,
    G = tag^payload, call(G),
    H = data^'$payload', call(H),
    findall(ok, tag^payload, [ok]),
    bagof(X, K^row(K,X), [1,2]),
    setof(Y, caller:(J^row(J,Y)), [1,2]),
    bagof(ok, (true, tag^payload), [ok]).
:- end_body(caller).
