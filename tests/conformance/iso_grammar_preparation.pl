% Part 3 sections 7.4, 7.5, 7.13, 7.14 and 8.18.1.
:- module(grammar_store).
:- export([token//1, item//1, part//1, scoped//0]).
:- end_module(grammar_store).
:- module(grammar_client).
:- export(verify/1).
:- end_module(grammar_client).

:- body(grammar_store).
:- discontiguous([token//1, spare//0]).
:- dynamic(item//1).
:- multifile(part//1).
scoped --> [store].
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
verify(Mode) :-
    expansion,
    controls,
    phrase_checks,
    qualification(Mode),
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

% Generate and parse with the same two-token look-ahead. The body and
% semicontext share both arguments and leave the rest of the list untouched.
peek(A,B), [A,B] --> [A,B].
stage(X), [tag(X)] --> [].
missing --> absent(x).
expansion :-
    phrase(peek(A,B), [a,b,c], Tail), A-B-Tail == a-b-[a,b,c],
    phrase(peek(x,y), Input, [x,y,z]), Input == [x,y,z],
    \+ phrase(peek(_,_), [a,b]),
    phrase((stage(X), [tag(k)]), [end], [end]), X == k,
    assertz((prefix(Y), [Y,mark] --> [Y])),
    findall(Z-R, phrase(prefix(Z), [a,b], R), [a-[a,mark,b]]),
    catch((phrase(missing, []), fail), error(existence_error(procedure, grammar_client:absent/3), _), true),
    catch((phrase(absent(x), []), fail), error(existence_error(procedure, grammar_client:absent/3), _), true).

% Exercise the same module-local calls from source, runtime and asserted bodies.
guarded(G) --> \+ [blocked], phrase(G), call(scoped), {current_prolog_flag(unknown,error)}.
controls :-
    findall(L, phrase(([], ([a] | [b] ; [a]), [z]), L), [[a,z],[b,z],[a,z]]),
    phrase(guarded(scoped), [client,client]),
    phrase((\+ [blocked], phrase(scoped), call(scoped)), [client,client]),
    assertz((late_guard(G) --> \+ [blocked], phrase(G), call(scoped), {current_prolog_flag(unknown,error)})),
    phrase(late_guard(scoped), [client,client,tail], [tail]),
    \+ phrase(late_guard([blocked]), [blocked,client]),
    asserta((forward(G) --> G)),
    findall(X, phrase(forward(token(X)), [x]), [first,middle,last]),
    % A cut in braces commits the grammar. A nested phrase owns its cut.
    findall(X, phrase((token(X), {true,!}), [x]), [first]),
    findall(X, phrase((token(X), phrase(!)), [x]), [first,middle,last]),
    findall(X, phrase((token(X), \+ (!, {fail})), [x]), [first,middle,last]),
    findall(X, phrase((token(X) -> [] | {X=otherwise}), [x]), [first]),
    findall(X, phrase((token(X) -> []), [x]), [first]),
    phrase(([a], [b] -> [c] ; [a], [d]), [a,d]),
    \+ phrase(([] -> [b] | [c]), [c]).

% Validate the expansion before running any braced goal. Implicit module
% lookup must not change the culprit, even when a branch is unreachable.
phrase_checks :-
    catch((phrase(({throw(ran)}, {17}), []), fail), error(type_error(callable, G), _), true),
    nonvar(G), G = ((throw(ran), []=A), 17, B=C),
    var(A), A == B, var(C), A \== C,
    catch((phrase(({throw(ran)}, 17), [], []), fail), error(type_error(callable, 17), _), true),
    catch((phrase(([] ; [x|_]), []), fail), error(instantiation_error, _), true),
    catch((phrase([x,y|bad], [], _), fail), error(type_error(list,[x,y|bad]), _), true),
    catch((phrase([], [x|bad]), fail), error(type_error(list,[x|bad]), _), true),
    phrase([x], [x|T], R), var(T), T == R,
    findall(X-Rest, phrase((token(X) ; {X=empty}), [x,y], Rest),
            [first-[y],middle-[y],last-[y],empty-[x,y]]),
    findall(X, phrase((token(X) ; {X=empty}), [x,y], [x,y]), [empty]),
    findall(X, phrase((token(X) ; {X=empty}), [x]), [first,middle,last]),
    findall(X, phrase((token(X) ; {X=empty}), [x], []), [first,middle,last]),
    \+ phrase(([], ! ; [x]), [x], []).

% StrictIso expands the colon literally. In Modern the explicit module
% applies to the whole grammar body, including a delayed non-terminal.
scoped --> [client].
qualified(X) --> grammar_store:([pre], token(X)).
qualification(strict) :-
    catch((phrase(qualified(_), []), fail), error(existence_error(procedure, grammar_client:(':')/4), _), true),
    catch((phrase(grammar_store:([pre], token(_)), []), fail),
        error(existence_error(procedure, grammar_client:(':')/4), _), true).
qualification(modern) :-
    findall(X, phrase(qualified(X), [pre,x]), [first,middle,last]),
    findall(X, phrase(grammar_store:([pre], token(X)), [pre,x]), [first,middle,last]),
    findall(X, phrase(grammar_store:(token(X), !), [x]), [first]),
    phrase(grammar_store:[a], [a,b], [b]),
    phrase((grammar_store:([], scoped), scoped), [store,client]),
    phrase(({G=scoped}, grammar_store:G), [store]),
    assertz((late --> grammar_store:([pre], token(last)))),
    phrase(late, [pre,x]).
:- end_body(grammar_client).
