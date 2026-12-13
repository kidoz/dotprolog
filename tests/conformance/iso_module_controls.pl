% Part 2 section 6.7. Each meta-call has its own cut scope and calling context.
:- module(control_source).
:- end_module(control_source).
:- module(control_client).
:- export(verify/0).
:- end_module(control_client).

:- body(control_source).
step(first).
step(_) :- throw(retry).
step(unreachable).
pick(a).
pick(b).
:- end_body(control_source).

:- body(control_client).
pick(c).
pick(d).
verify :-
    check_call,
    check_catch,
    check_throw.

check_call :-
    findall(X, call(control_source:((pick(X), !) ; X = fallback)), [a]),
    findall(Y, control_source:call((pick(Y), (!, true))), [a]),
    findall(Z, call(control_source:(G = pick(Z), G, !)), [a]),
    findall(V, call((M = control_source, M:pick(V), control_client:(!, true))), [a]),
    findall(W, (call(control_source:(pick(W), !)) ; W = outside), [a,outside]),
    findall(T, call(control_source:(pick(T), call(!))), [a,b]).

check_catch :-
    findall(X, control_source:catch((pick(X), !), _, fail), [a]),
    findall(Y, control_source:catch(throw(stop), stop, (pick(Y), !)), [a]),
    findall(Z, catch(control_source:step(Z), retry, pick(Z)), [first,c,d]),
    findall(W, control_source:catch(step(W), retry, control_client:pick(W)), [first,c,d]),
    catch(true, _, control_source:4),
    catch(control_source:throw(payload(user:4)), payload(user:4), true),
    catch((catch(throw(go), go, control_source:4), fail), error(type_error(callable, control_source:4), _), true).

check_throw :-
    catch(control_source:(X = bound, throw(pair(X, V, V))), pair(bound, A, B), true),
    var(X), var(V), var(A), A == B, A \== V,
    catch(control_source:catch(throw(pair(one, two)), pair(Y, wrong), fail), pair(one, two), var(Y)),
    catch(control_source:catch(throw(original), original, throw(again)), again, true),
    catch(control_source:throw(_), error(instantiation_error, _), true).
:- end_body(control_client).
