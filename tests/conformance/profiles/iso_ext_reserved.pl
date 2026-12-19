'$profile_value'(ok).
verify :- G =.. ['$profile_value',X], call(G), X == ok.
