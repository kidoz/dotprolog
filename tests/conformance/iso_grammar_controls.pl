% Part 3, 5.5.13 and 7.13–7.14. A missing non-terminal has two extra arguments.
:- module(dcg_checks).
:- export(verify/1).
:- end_module(dcg_checks).
:- body(dcg_checks).
missing --> absent(one,two).
pick(first) --> [x].
pick(second) --> [x].
pick(first) --> [x].
soft(X) --> ('*->'(pick(X), [y]) ; {X=otherwise}).
combined(X,Y) --> [], call(pick(X)), phrase(pick(Y)).

verify(Mode) :-
    current_op(1105, xfy, '|'),
    findall(X-Y, phrase(combined(X,Y), [x,x]),
            [first-first, first-second, first-first,
             second-first, second-second, second-first,
             first-first, first-second, first-first]),
    phrase(([], [x]), [x|Tail], Rest), var(Tail), Rest == Tail,
    findall(X, phrase((pick(X) -> []), [x]), [first]),
    extension(Mode),
    assertz((late --> absent(one,two))),
    missing_error(missing),
    missing_error(late),
    missing_error(absent(one,two)),
    set_prolog_flag(unknown, fail),
    \+ phrase(missing, []), \+ phrase(late, []), \+ phrase(absent(one,two), []).

missing_error(Body) :-
    catch((phrase(Body, []) -> E = succeeded ; E = failed), error(Error,_), E = Error),
    E == existence_error(procedure, dcg_checks:absent/4).

extension(strict) :-
    soft_error(soft(_)),
    soft_error('*->'(pick(_), [y])).
extension(modern) :-
    findall(X, phrase(soft(X), [x,y]), [first,second,first]),
    findall(X, phrase(soft(X), []), [otherwise]),
    \+ phrase(soft(_), [x]),
    findall(X, phrase('*->'(pick(X), [y]), [x,y]), [first,second,first]).

soft_error(Body) :-
    catch((phrase(Body, [x,y]) -> E = succeeded ; E = failed), error(Error,_), E = Error),
    E == existence_error(procedure, dcg_checks:('*->')/4).
:- end_body(dcg_checks).
