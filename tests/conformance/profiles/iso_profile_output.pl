direct :- writeln(direct).
indirect :- G =.. [writeln,indirect], call(G).

verify(strict) :-
    catch((direct, fail), error(A,_), true),
    A == existence_error(procedure,writeln/1),
    catch((indirect, fail), error(B,_), true), B == A,
    write(recovered).
verify(modern) :- direct, indirect, write(recovered).
