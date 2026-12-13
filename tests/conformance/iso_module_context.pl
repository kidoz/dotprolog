:- module(context_source).
:- export(round_trip/1).
:- end_module(context_source).
:- module(context_client).
:- export(verify/0).
:- end_module(context_client).

:- body(context_source).
round_trip(T) :-
    op(500, xfx, joins),
    char_conversion(x, y),
    set_prolog_flag(char_conversion, on),
    set_prolog_flag(double_quotes, atom),
    current_input(I), current_output(O),
    read_term(I, T, []), T == joins(y, ok),
    write(T), nl, write(O, T), nl,
    writeq(T), nl, writeq(O, T), nl,
    write_term(T, [ignore_ops(true)]), nl,
    G = write_term(O, T, [quoted(true)]), call(G), nl.
:- end_body(context_source).

:- body(context_client).
:- import(context_source).
verify :-
    round_trip(T),
    context_source:current_op(500, xfx, joins),
    context_source:current_char_conversion(x, y),
    context_source:current_prolog_flag(double_quotes, atom),
    \+ current_op(_, _, joins),
    \+ current_char_conversion(x, y),
    current_prolog_flag(double_quotes, chars),
    read_term(X, []), X == x,
    writeq(T), nl.
:- end_body(context_client).
