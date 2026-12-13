:- module(update_source).
:- export(entry/1).
:- end_module(update_source).
:- module(update_bridge).
:- reexport(update_source).
:- end_module(update_bridge).
:- module(update_client).
:- export(check_client/0).
:- end_module(update_client).

:- body(update_source).
:- dynamic(entry/1).
entry(original).
entry(second).
:- end_body(update_source).

:- body(update_client).
:- import(update_bridge).
check_client :-
    catch((asserta(atom_length(a, 2)), fail), error(permission_error(modify, static_procedure, atom_length/2), _), true),
    catch((assertz((call(_) :- true)), fail), error(permission_error(modify, static_procedure, call/1), _), true),
    catch((retract(true), fail), error(permission_error(modify, static_procedure, true/0), _), true),
    catch((retractall((_, _)), fail), error(permission_error(modify, static_procedure, (',')/2), _), true),
    catch((abolish((;)/2), fail), error(permission_error(modify, static_procedure, (;)/2), _), true),
    atom_length(a, 1),
    \+ current_predicate(atom_length/2),
    catch((retractall(entry(_)), fail), error(permission_error(modify, implicit, entry/1), _), true),
    G = retractall(entry(_)),
    catch((call(G), fail), error(permission_error(modify, implicit, entry/1), _), true),
    catch((assertz(entry(extra)), fail), error(permission_error(modify, implicit, entry/1), _), true),
    findall(X, entry(X), [original,second]),
    check_negation,
    check_recursion,
    check_redo.

blocked(client).

% Negation receives its argument when the rule runs. Inspection retains the source argument.
check_negation :-
    asserta((update_source:allowed(X) :- \+ blocked(X))),
    clause(update_source:allowed(Y), B), B == update_client:(\+ blocked(Y)),
    update_source:allowed(other), \+ update_source:allowed(client),
    retract((update_source:allowed(Z) :- update_client:(\+ blocked(Z)))), var(Z),
    assertz(update_source:(deny(G) :- \+ G)),
    clause(update_source:deny(V), Body), Body == (\+ V), var(V),
    update_source:deny(fail), \+ update_source:deny(true),
    retract((update_source:deny(A) :- \+ A)), var(A),
    Bad = (\+ 4),
    assertz(update_source:(delayed :- (fail, Bad))),
    \+ update_source:delayed,
    Rule = (delayed :- Bad), call(asserta(update_source:Rule)),
    catch((update_source:delayed, fail), error(type_error(callable, 4), _), true),
    findall(R, retract((update_source:delayed :- R)), [Bad,(fail,Bad)]),
    \+ retract((update_source:delayed :- Bad)).

% A rule can refer to the new procedure before another clause has defined it.
check_recursion :-
    assertz(update_source:(chain(s(N)) :- chain(N))),
    asserta(update_source:chain(z)),
    update_source:chain(s(s(z))),
    abolish(update_source:chain/1),
    \+ current_predicate(update_source:chain/1).

% Redo still returns a matching clause removed by a nested call. A new definition survives.
check_redo :-
    assertz(update_source:item(middle)),
    asserta(update_source:item(first)),
    assertz(update_source:item(middle)),
    findall(X, (retract(update_source:item(X)),
                (X == first ->
                    (retract(update_source:item(middle)) -> true),
                    abolish(update_source:item/1),
                    assertz(update_source:item(replacement))
                ; true)), [first,middle,middle]),
    findall(Y, update_source:item(Y), [replacement]),
    abolish(update_source:item/1),
    abolish(update_source:item/1),
    \+ current_predicate(update_source:item/1).
:- end_body(update_client).

:- import([update_bridge, update_source]).
verify_updates :-
    catch((asserta((update_source:write(_) :- true)), fail), error(permission_error(modify, static_procedure, write/1), _), true),
    catch((assertz(update_source:(! :- true)), fail), error(permission_error(modify, static_procedure, !/0), _), true),
    catch((retract(update_source:fail), fail), error(permission_error(modify, static_procedure, fail/0), _), true),
    Goal = abolish(update_client:update_source:catch/3),
    catch((call(Goal), fail), error(permission_error(modify, static_procedure, catch/3), _), true),
    \+ current_predicate(update_source:write/1),
    catch((asserta(entry(first)), fail), error(permission_error(modify, implicit, entry/1), _), true),
    catch((assertz(entry(last)), fail), error(permission_error(modify, implicit, entry/1), _), true),
    catch((retract(entry(original)), fail), error(permission_error(modify, implicit, entry/1), _), true),
    catch((retractall(entry(_)), fail), error(permission_error(modify, implicit, entry/1), _), true),
    catch((abolish(entry/1), fail), error(permission_error(modify, implicit, entry/1), _), true),
    catch((clause(entry(_), _), fail), error(permission_error(access, implicit, entry/1), _), true),
    G = abolish(entry/1),
    catch((call(G), fail), error(permission_error(modify, implicit, entry/1), _), true),
    catch((update_bridge:retract(entry(_)), fail), error(permission_error(modify, implicit, entry/1), _), true),
    update_client:check_client,
    predicate_property(entry(_), defined_in(Owner)),
    asserta(Owner:entry(first)),
    update_source:assertz(entry(last)),
    findall(Y, entry(Y), [first,original,second,last]),
    findall(Z, retract(Owner:entry(Z)), [first,original,second,last]),
    current_predicate(update_bridge:entry/1),
    assertz(Owner:entry(only)),
    update_source:retractall(entry(_)),
    \+ entry(_),
    abolish(Owner:entry/1),
    \+ current_predicate(update_client:entry/1),
    \+ current_predicate(update_source:entry/1),
    catch((assertz(entry(hidden)), fail), error(permission_error(modify, implicit, entry/1), _), true),
    assertz(Owner:entry(restored)),
    findall(W, update_client:entry(W), [restored]).
