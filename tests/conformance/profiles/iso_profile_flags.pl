verify(strict) :-
    catch((current_prolog_flag(occurs_check,_), fail), error(Read,_), true),
    Read == domain_error(prolog_flag,occurs_check),
    catch((set_prolog_flag(occurs_check,true), fail), error(Write,_), true),
    Write == domain_error(prolog_flag,occurs_check),
    \+ (current_prolog_flag(F,_), F == occurs_check),
    X = f(X), nonvar(X).
verify(modern) :-
    findall(V, (current_prolog_flag(F,V), F == occurs_check), Flags),
    Flags == [false],
    set_prolog_flag(occurs_check,true), \+ (X = f(X)), var(X),
    catch((set_prolog_flag(occurs_check,maybe), fail), error(E,_), true),
    E == domain_error(flag_value,occurs_check+maybe),
    current_prolog_flag(occurs_check,true),
    set_prolog_flag(occurs_check,false), X = f(X), nonvar(X).
