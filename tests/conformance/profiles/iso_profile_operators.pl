% A rejected postfix declaration must leave the infix declaration intact.
verify(Mode) :-
    findall(P-S, current_op(P, S, 'xor'), Xor),
    findall(P-S, current_op(P, S, '*->'), Soft),
    operators(Mode, Xor, Soft),
    current_op(400, yfx, 'div'), current_op(200, fy, '+'),
    op(650, xfy, connects),
    catch((op(300, yf, connects), fail), error(E,_), true),
    E == permission_error(create,operator,connects),
    findall(op(P,S,N), (current_op(P,S,N), N == connects), Remaining),
    Remaining == [op(650,xfy,connects)],
    op(0, xfy, connects), \+ current_op(_, _, connects),
    writeq(xor(1,2)).

operators(strict, [], []).
operators(modern, [500-yfx], [1050-xfy]).
