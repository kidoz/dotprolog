% Part 2, 4.4 and 6.2. Interface settings apply to the body, even when
% another module's body and ordinary user clauses intervene.
:- module(words).
:- op(500, xfy, joins).
:- char_conversion(x, z).
:- set_prolog_flag(double_quotes, atom).
:- export([sample/1, x/0]).
:- end_module(words).
:- module(consumer).
:- export(verify/0).
:- end_module(consumer).

sample(user).
plain(x, "ok").

:- body(words).
'x'.
sample(x joins left joins "ok").
:- end_body(words).

:- body(consumer).
:- import(words, sample/1).
verify :-
    current_op(600, xfy, ':'),
    words:current_op(500, xfy, joins), \+ current_op(_, _, joins),
    words:current_char_conversion('x', z), \+ current_char_conversion('x', _),
    words:current_prolog_flag(double_quotes, atom), current_prolog_flag(double_quotes, chars),
    predicate_property(words:x, exported), \+ current_predicate(x/0),
    findall(A, sample(A), [joins(z,joins(left,ok)),later]),
    findall(B, user:sample(B), [user]),
    user:plain(x, [o,k]),
    qualified(C), C == consumer:(words:sample(later)),
    call(C).
qualified(consumer:words:sample(later)).
:- end_body(consumer).

:- body(words).
sample(later).
:- end_body(words).
