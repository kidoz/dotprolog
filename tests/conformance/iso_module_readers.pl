% The same source and stream text must use each module's own reader state.
:- module(left_reader).
:- op(550, yfx, links).
:- char_conversion(q, z).
:- set_prolog_flag(double_quotes, codes).
:- export([parsed/1, consume/1]).
:- end_module(left_reader).
:- module(right_reader).
:- op(550, xfy, links).
:- char_conversion(q, w).
:- set_prolog_flag(double_quotes, atom).
:- export([parsed/1, consume/1]).
:- end_module(right_reader).
:- module(reader_client).
:- export(verify/0).
:- end_module(reader_client).

:- body(right_reader).
parsed(q links b links "a").
consume(T) :- read_term(T, []).
:- end_body(right_reader).
:- body(left_reader).
parsed(q links b links "a").
consume(T) :- read_term(T, []).
:- end_body(left_reader).

:- body(reader_client).
verify :-
    left_reader:parsed(L), L == links(links(z,b),[97]),
    right_reader:parsed(R), R == links(w,links(b,a)),
    left_reader:consume(L1), L1 == L,
    G = right_reader:consume(R1), call(G), R1 == R,
    left_reader:current_op(550, yfx, links),
    right_reader:current_op(550, xfy, links),
    left_reader:current_char_conversion(q, z),
    right_reader:current_prolog_flag(double_quotes, atom),
    \+ current_op(_, _, links), current_prolog_flag(double_quotes, chars),
    read(T), T == q, read(End), End == end_of_file.
:- end_body(reader_client).
