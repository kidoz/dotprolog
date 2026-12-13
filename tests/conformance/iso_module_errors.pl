% Part 2 sections 6.10, 7.2 and 7.4. Rejected operations must preserve the database.
:- module(error_store).
:- export(saved/1).
:- end_module(error_store).
:- module(error_client).
:- export(verify/0).
:- end_module(error_client).

:- body(error_store).
:- dynamic(saved/1).
:- dynamic(lookup/1).
saved(original).
:- end_body(error_store).

:- body(error_client).
:- import(error_store).
verify :-
    check_properties,
    check_indicators,
    check_qualifiers,
    check_heads,
    check_bodies,
    findall(X, saved(X), [original]),
    \+ current_predicate(error_store:rejected/0).

check_properties :-
    catch((predicate_property(error_store:X, public), fail), error(instantiation_error, _), true), var(X),
    Goal = predicate_property(user:error_store:Y, _),
    catch((call(Goal), fail), error(instantiation_error, _), true), var(Y),
    catch((predicate_property(M:saved(_), public), fail), error(instantiation_error, _), true), var(M),
    catch((predicate_property(error_store:42, public), fail), error(type_error(callable, 42), _), true),
    catch((predicate_property(no_store:saved(_), public), fail), error(existence_error(module, no_store), _), true),
    catch((clause(saved(_), _), fail), error(permission_error(access, implicit, saved/1), _), true),
    invalid_property(unknown),
    invalid_property(defined_in(42)),
    invalid_property(imported_from(bad(module))),
    invalid_property(metapredicate(atom)),
    invalid_property(metapredicate(run(:, wrong))),
    invalid_property(metapredicate(run(1))),
    findall(From, predicate_property(saved(_), imported_from(From)), [error_store]),
    \+ predicate_property(saved(_), defined_in(error_client)),
    findall(modes(A,B), predicate_property(clause(_,_), metapredicate(clause(A,B))), [modes(':','*')]),
    \+ predicate_property(clause(_,_), metapredicate(clause(*,*))).

invalid_property(P) :-
    catch((predicate_property(saved(_), P), fail), error(domain_error(predicate_property, Culprit), _), true),
    Culprit == P.

check_indicators :-
    catch((abolish(error_store:bad(foo)), fail), error(type_error(predicate_indicator, bad(foo)), _), true),
    catch((abolish(error_store:_/1), fail), error(instantiation_error, _), true),
    catch((abolish(error_store:saved/_), fail), error(instantiation_error, _), true),
    catch((abolish(error_store:4/1), fail), error(type_error(atom, 4), _), true),
    catch((abolish(error_store:saved/1.0), fail), error(type_error(integer, 1.0), _), true),
    catch((abolish(error_store:saved/(-1)), fail), error(domain_error(not_less_than_zero, -1), _), true),
    current_prolog_flag(max_arity, Max),
    abolish(error_store:saved/Max),
    Over is Max + 1,
    catch((abolish(error_store:saved/Over), fail), error(representation_error(max_arity), _), true),
    Huge is 1 << 80,
    Negative is -Huge,
    Goal = abolish(error_store:saved/Huge),
    catch((call(Goal), fail), error(representation_error(max_arity), _), true),
    catch((error_store:abolish(saved/Negative), fail), error(domain_error(not_less_than_zero, Negative), _), true),
    catch((abolish(error_store:4/bad), fail), error(type_error(integer, bad), _), true),
    catch((abolish(error_store:_/(-1)), fail), error(domain_error(not_less_than_zero, -1), _), true).

check_qualifiers :-
    catch((asserta(M:saved(extra)), fail), error(instantiation_error, _), true), var(M),
    catch((assertz((error_store:42:saved(extra) :- true)), fail), error(type_error(atom, 42), _), true),
    catch((retract(error_store:no_store:saved(_)), fail), error(existence_error(module, no_store), _), true),
    catch((abolish(error_client:_:saved/1), fail), error(instantiation_error, _), true),
    catch((abolish(error_store:42:bad), fail), error(type_error(atom, 42), _), true),
    catch((abolish(no_store:saved/(-1)), fail), error(existence_error(module, no_store), _), true),
    catch((abolish(saved/1), fail), error(permission_error(modify, implicit, saved/1), _), true).

% The outer qualifier belongs to the clause. An inner one is part of the rule head.
check_heads :-
    catch((asserta((error_store:42 :- true)), fail), error(type_error(callable, error_store:42), _), true),
    Bad = user:error_store:42,
    Goal = assertz(error_client:(Bad :- true)),
    catch((call(Goal), fail), error(type_error(callable, Culprit), _), true), Culprit == Bad,
    catch((assertz(error_store:(42 :- true)), fail), error(type_error(callable, 42), _), true),
    catch((asserta(error_store:42), fail), error(type_error(callable, 42), _), true),
    catch((retract((error_store:42 :- true)), fail), error(type_error(callable, 42), _), true),
    catch((retract((error_store:_ :- true)), fail), error(instantiation_error, _), true).

check_bodies :-
    Bad = user:(true, 4),
    catch((asserta(error_store:(rejected :- Bad)), fail), error(type_error(callable, Bad), _), true),
    catch((assertz((error_store:rejected :- error_store:3)), fail), error(type_error(callable, error_store:3), _), true),
    catch((assertz((error_store:rejected :- 42:true)), fail), error(type_error(callable, 42:true), _), true),
    catch((retract((error_store:saved(_) :- 4)), fail), error(type_error(callable, 4), _), true),
    Goal = retract(error_store:(saved(_) :- Bad)),
    catch((call(Goal), fail), error(type_error(callable, Bad), _), true),
    catch((retract((saved(_) :- 4)), fail), error(permission_error(modify, implicit, saved/1), _), true),
    catch((assertz((write(_) :- 4)), fail), error(type_error(callable, 4), _), true),
    clause(error_store:saved(original), true),
    assertz(error_store:(lookup(M) :- M:saved(original))),
    error_store:lookup(error_store).
:- end_body(error_client).
