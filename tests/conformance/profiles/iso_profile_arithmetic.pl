verify(strict) :-
    catch((X is rdiv(6,9), fail), error(Direct,_), true),
    Direct == type_error(evaluable,'rdiv'/2), var(X),
    Expr =.. ['rdiv',6,9],
    catch((Y is Expr, fail), error(Indirect,_), true),
    Indirect == Direct, var(Y), 2 =:= 6 // 3.
verify(modern) :-
    X is rdiv(6,9), Expr =.. ['rdiv',2,3], Y is Expr,
    X == Y, X * 3 =:= 2, X > 0, X < 1.
