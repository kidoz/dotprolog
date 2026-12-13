:- module(visibility_source).
:- export(item/1).
:- end_module(visibility_source).
:- module(visibility_bridge).
:- reexport(visibility_source).
:- end_module(visibility_bridge).
:- module(visibility_client).
:- export(verify/0).
:- end_module(visibility_client).

:- body(visibility_source).
:- dynamic(item/1).
item(a).
item(b).
item(c).
hidden(X) :- item(X).
:- end_body(visibility_source).

:- body(visibility_client).
:- import([visibility_source, visibility_bridge]).
verify :-
    findall(M, (current_module(M), M == visibility_bridge), [visibility_bridge]),
    current_module(visibility_source),
    \+ current_module(visibility_absent),
    findall(PI, current_predicate(PI), Visible),
    sort(Visible, [item/1,verify/0]), Visible = [_,_],
    findall(N, current_predicate(visibility_client:visibility_source:hidden/N), [1]),
    catch((clause(item(_), _), fail), error(permission_error(access, implicit, item/1), _), true),
    catch((clause(visibility_source:write(_), _), fail), error(permission_error(access, private_procedure, write/1), _), true),
    catch((clause(call(_), _), fail), error(permission_error(access, private_procedure, call/1), _), true),
    clause(visibility_source:hidden(X), item(Y)), var(X), X == Y,
    findall(Z, (clause(visibility_source:item(Z), true),
                (Z == a -> abolish(visibility_source:item/1) ; true)), [a,b,c]),
    \+ current_predicate(item/1),
    \+ clause(visibility_source:item(_), _),
    assertz(visibility_source:item(first)),
    assertz(visibility_source:item(last)),
    findall(R, (retract(visibility_source:item(R)),
                (R == first -> abolish(visibility_source:item/1) ; true)), [first,last]),
    assertz(visibility_source:item(new)),
    findall(I, visibility_bridge:current_predicate(I), [item/1]),
    % A fresh call sees the abolition while the outer enumeration keeps both suppliers.
    findall(From, (predicate_property(item(X), imported_from(From)), var(X),
                   (From == visibility_source ->
                       abolish(visibility_source:item/1), \+ predicate_property(item(_), _)
                   ; true)), [visibility_source, visibility_bridge]),
    assertz(visibility_source:item(restored)),
    Goal = visibility_client:predicate_property(item(_), Property),
    findall(Property, (call(Goal), (Property == dynamic -> abolish(visibility_source:item/1) ; true)),
            [dynamic, public, imported_from(visibility_source), imported_from(visibility_bridge), defined_in(visibility_source)]),
    \+ predicate_property(item(_), _),
    assertz(visibility_source:item(current)),
    findall(P, (current_predicate(P),
                (current_predicate(item/1) ->
                    abolish(visibility_source:item/1), assertz(later)
                ; true)), Before),
    sort(Before, [item/1,verify/0]), Before = [_,_],
    current_predicate(later/0),
    \+ current_predicate(visibility_bridge:item/1).
:- end_body(visibility_client).
