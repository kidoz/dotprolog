% The ordinary data argument and the callable argument share a variable.
:- module(observer).
:- metapredicate(observe(*,:,*)).
:- end_module(observer).
:- module(trace_client).
:- export(verify/0).
:- end_module(trace_client).
:- body(observer).
observe(Tag, M:G, start(M,Tag,G)).
observe(Tag, M:G, answer(M,Tag,G)) :- call(M:G).
pick(owner).
:- end_body(observer).

:- body(trace_client).
:- import(observer).
pick(red).
pick(red).
pick(blue).
verify :-
    current_prolog_flag(colon_sets_calling_context, true),
    predicate_property(observe(_,_,_), metapredicate(observe(*,:,*))),
    predicate_property(findall(_,_,_), metapredicate(findall(*,:,*))),
    predicate_property(once(_), metapredicate(once(:))),
    findall(E, observe(X, pick(X), E), Local),
    Local = [start(trace_client,A,pick(B))|Tail], var(A), A == B,
    Tail == [answer(trace_client,red,pick(red)),answer(trace_client,red,pick(red)),
             answer(trace_client,blue,pick(blue))],
    G = observer:observe(Y, pick(Y), F),
    findall(F, call(G), [start(observer,_,pick(_)),answer(observer,owner,pick(owner))]),
    findall(V, observer:once(trace_client:pick(V)), [red]),
    findall(W, observer:once(pick(W)), [owner]).
:- end_body(trace_client).
