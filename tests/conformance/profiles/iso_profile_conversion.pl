% The host supplies four identical terms. Only the second is converted.
verify(_) :-
    current_prolog_flag(char_conversion, on),
    \+ current_char_conversion(_,_),
    read(A), A == q,
    char_conversion(q,z), current_char_conversion(q,z),
    read(B), B == z,
    set_prolog_flag(char_conversion, off),
    read(C), C == q,
    char_conversion(q,q), set_prolog_flag(char_conversion, on),
    \+ current_char_conversion(q,_), read(D), D == q,
    read(End), End == end_of_file.
