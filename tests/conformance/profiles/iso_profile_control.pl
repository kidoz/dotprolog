verify(strict) :-
    Goal =.. ['*->',write(leak),true],
    catch((call(Goal), fail), error(E,_), true),
    E == permission_error(access,implementation_specific_feature,('*->')/2).
verify(modern) :-
    Goal =.. ['*->',(X=a ; X=b ; X=a),true],
    findall(X, call((Goal ; X=otherwise)), Answers),
    Answers == [a,b,a].
