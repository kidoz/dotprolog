verify(Mode) :-
    catch((write_term(leak,[spacing(compact)]), fail), error(E,_), true),
    E == domain_error(write_option,spacing(compact)),
    spacing(Mode),
    write(done).

spacing(strict) :-
    catch((write_term(f(a,b),[spacing(next_argument)]), fail), error(E,_), true),
    E == domain_error(write_option,spacing(next_argument)).
spacing(modern) :-
    write_term(f(a,b),[spacing(next_argument)]).
