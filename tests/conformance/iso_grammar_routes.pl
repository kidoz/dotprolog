% A two-argument non-terminal has two additional difference-list arguments.
:- module(route_words).
:- export([route//2, stop//1]).
:- end_module(route_words).
:- module(route_parser).
:- export(verify/1).
:- end_module(route_parser).
:- body(route_words).
stop(east) --> [east].
stop(west) --> [west].
route(From, To) --> stop(From), [to], stop(To).
:- end_body(route_words).
:- body(route_parser).
:- import(route_words, [route//2, stop//1]).
verify(_) :-
    findall(A, current_predicate(route/A), [4]),
    findall(B, current_predicate(stop/B), [3]),
    predicate_property(route(_,_,_,_), defined_in(route_words)),
    findall(F-T, phrase(route(F,T), [east,to,west]), [east-west]),
    \+ phrase(route(_,_), [east,to,west,again]),
    findall(X-R, phrase(route(east,X), [east,to,west,again], R), [west-[again]]),
    findall(W, phrase(route(_,_), W), Words),
    Words == [[east,to,east],[east,to,west],[west,to,east],[west,to,west]],
    findall(All, phrase(route(_,_), All, []), Full), Full == Words,
    findall(P, phrase(route(west,_), P, [end]), [[west,to,east,end],[west,to,west,end]]),
    phrase(stop(S), [east|Tail], Rest), S == east, var(Tail), Tail == Rest.
:- end_body(route_parser).
