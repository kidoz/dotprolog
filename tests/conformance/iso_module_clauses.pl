% Part 2 sections 6.2.6 and 6.3. Keep clause order across non-adjacent bodies.
:- module(series).
:- export([sample_value/2, step_value/1, first_only/1, live_value/1]).
:- end_module(series).
:- module(series_bridge).
:- reexport(series).
:- end_module(series_bridge).
:- module(series_client).
:- export(verify/0).
:- end_module(series_client).

:- body(series).
:- discontiguous([sample_value/2, first_only/1]).
:- multifile([step_value/1, first_only/1]).
:- dynamic(live_value/1).
sample_value(a, first).
sample_value(_, shared).
step_value(old).
step_value(X) :- local_step(X).
first_only(head) :- !.
live_value(left).
local_step(rule).
:- end_body(series).

:- body(series_client).
:- import([series_bridge, series]).
local_step(wrong).
verify :-
    findall(V, sample_value(a,V), [first,shared,second,first]),
    findall(V, series_bridge:sample_value(b,V), [shared,last]),
    findall(K-V, series:sample_value(K,V), Calls),
    findall(K-V, clause(series:sample_value(K,V),true), Stored),
    Calls = [a-first,T-shared,a-second,a-first,b-last], var(T), Calls = Stored,
    findall(V, (G = sample_value(a,V), call(G)), [first,shared,second,first]),
    findall(V, step_value(V), [old,rule,middle]),
    findall(V, first_only(V), [head]),
    findall(V, live_value(V), [left,right]),
    findall(V, clause(series:live_value(V),true), [left,right]),
    findall(M, predicate_property(sample_value(_,_),imported_from(M)), [series_bridge,series]),
    findall(M, predicate_property(sample_value(_,_),defined_in(M)), [series]),
    findall(N, current_predicate(sample_value/N), [2]),
    predicate_property(sample_value(_,_), static),
    \+ predicate_property(sample_value(_,_), multifile),
    predicate_property(step_value(_), multifile),
    \+ current_predicate(series_bridge:local_step/1),
    series:local_step(rule).
:- end_body(series_client).

:- body(series).
sample_value(a, second).
step_value(middle).
first_only(tail).
live_value(right).
:- end_body(series).

:- body(series).
:- discontiguous(sample_value/2).
sample_value(a, first).
sample_value(b, last).
:- end_body(series).
