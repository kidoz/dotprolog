:- module(thrower).
:- export(step/1).
:- end_module(thrower).
:- module(rescuer).
:- export(verify/0).
:- end_module(rescuer).

:- body(thrower).
step(first).
step(X) :- X = transient, throw(packet(X,A,A)).
step(unreachable).
resume(owner).
:- end_body(thrower).

:- body(rescuer).
:- import(thrower).
resume(local).
recover(X, A, B) :- var(X), var(A), A == B, resume(X).
verify :-
    findall(X, catch(step(X), packet(transient,A,B), recover(X,A,B)), [first,local]),
    findall(Y, thrower:catch(step(Y), packet(transient,_,_), resume(Y)), [first,owner]),
    catch(thrower:catch(throw(inner), inner, throw(outer)), Ball, resume(Z)),
    Ball == outer, Z == local,
    catch(thrower:throw(data(V,V)), data(L,R), true),
    var(V), var(L), L == R, L \== V.
:- end_body(rescuer).
