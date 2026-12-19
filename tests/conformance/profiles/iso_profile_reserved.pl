verify(strict) :-
    G =.. ['$profile_item',ok],
    catch((assertz(G), fail), error(Modify,_), true),
    Modify == permission_error(modify,implementation_specific_feature,'$profile_item'/1),
    catch((call(G), fail), error(Access,_), true),
    Access == permission_error(access,implementation_specific_feature,'$profile_item'/1),
    catch((clause(G,_), fail), error(Read,_), true), Read == Access.
verify(modern) :-
    G =.. ['$profile_item',ok], assertz(G),
    H =.. ['$profile_item',X],
    findall(X, call(H), Values), Values == [ok],
    clause(G,true), retract(G), \+ call(G).
