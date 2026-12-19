% Unlike included text, an ensured unit starts with the entering convention.
entering("ab").
:- set_prolog_flag(double_quotes, atom).
:- ensure_loaded('lib/quoted.pl').
resumed("ab").

verify :-
    entering(A), A == [a,b],
    child(B), B == A,
    changed(C), C == [97,98],
    resumed(D), D == ab.
