% Part 3 sections 7.4 and 7.5. Both spellings contribute to one procedure.
:- module(grammar_store).
:- export([token//1, item//1, part//1]).
:- end_module(grammar_store).
:- module(grammar_client).
:- export(verify/0).
:- end_module(grammar_client).

:- body(grammar_store).
:- discontiguous([token//1, spare//0]).
:- dynamic(item//1).
:- multifile(part//1).
token(first) --> [x].
item(ordinary, [x|Tail], Tail).
part(rule) --> [x].
token(middle, [x|Tail], Tail).
item(grammar) --> [x].
:- end_body(grammar_store).
:- body(grammar_store).
token(last) --> [x].
part(clause, [x|Tail], Tail).
:- end_body(grammar_store).

:- body(grammar_client).
:- import(grammar_store, [token//1, item//1, part//1]).
verify :-
    current_op(1105, xfy, '|'),
    findall(A, current_predicate(token/A), [3]),
    findall(X, phrase(token(X), [x]), [first,middle,last]),
    findall(Y, clause(grammar_store:token(Y,_,_), _), [first,middle,last]),
    findall(Z, phrase(part(Z), [x]), [rule,clause]),
    predicate_property(item(_,_,_), dynamic),
    findall(I, phrase(item(I), [x]), [ordinary,grammar]),
    assertz(grammar_store:(item(added) --> [x])),
    asserta(grammar_store:(item(start) --> [x])),
    findall(J, phrase(item(J), [x]), [start,ordinary,grammar,added]),
    findall(K, clause(grammar_store:item(K,_,_), _), [start,ordinary,grammar,added]),
    findall(L, retract((grammar_store:item(L,_,_) :- _)), [start,ordinary,grammar,added]),
    \+ phrase(item(_), [x]).
:- end_body(grammar_client).
