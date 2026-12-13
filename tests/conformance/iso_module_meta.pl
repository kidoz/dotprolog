% Part 2 section 6.4. The term passed to a metapredicate is observable before call/1.
:- module(meta_owner).
:- metapredicate([meta_seen(:,*), meta_forward(:,*), meta_slots(:,*,:,*)]).
:- metapredicate((meta_trace(:,*), meta_invoke(:,*))).
:- end_module(meta_owner).
:- module(meta_bridge).
:- reexport(meta_owner).
:- end_module(meta_bridge).
:- module(meta_client).
:- export(verify/0).
:- end_module(meta_client).

:- body(meta_owner).
meta_seen(G, G).
meta_forward(G, Seen) :- meta_seen(G, Seen).
meta_slots(A, B, C, row(A,B,C)).
meta_trace(M:G, enter(M,G)).
meta_trace(M:G, exit(M,G)) :- call(M:G).
meta_invoke(G, Seen) :- meta_forward(G, Seen), call(G).
pick(owner).
:- end_body(meta_owner).

:- body(meta_client).
:- import(meta_bridge).
pick(first).
pick(second).
via(G, Seen) :- meta_forward(G, Seen).
built(G, Seen) :- Q = meta_forward(G, Seen), call(Q).

verify :-
    check_context_flag,
    check_forwarding,
    check_trace,
    check_properties.

% The same fixed flag governs direct, qualified and runtime-built calls.
check_context_flag :-
    findall(V, (current_prolog_flag(F,V), F == colon_sets_calling_context), [true]),
    \+ meta_owner:current_prolog_flag(colon_sets_calling_context, false),
    catch((set_prolog_flag(colon_sets_calling_context, true), fail),
          error(permission_error(modify, flag, colon_sets_calling_context), _), true),
    Change = meta_owner:set_prolog_flag(colon_sets_calling_context, false),
    catch((call(Change), fail),
          error(permission_error(modify, flag, colon_sets_calling_context), _), true),
    catch((meta_bridge:set_prolog_flag(colon_sets_calling_context, on), fail),
          error(domain_error(flag_value, colon_sets_calling_context+on), _), true),
    catch((set_prolog_flag(colon_sets_calling_context, X), fail), error(instantiation_error, _), true),
    var(X),
    meta_owner:current_prolog_flag(colon_sets_calling_context, true),
    user:current_prolog_flag(colon_sets_calling_context, true),
    meta_seen(local, A), A == meta_client:local,
    Goal = meta_bridge:meta_seen(local, B), call(Goal), B == meta_bridge:local.

check_forwarding :-
    via(pick(X), A), A == meta_client:pick(X), var(X),
    G = meta_owner:pick(Y),
    meta_seen(G, B), B == G, via(G, C), C == G, built(G, D), D == G,
    meta_forward(meta_client:meta_owner:pick(Y), Nested),
    Nested == meta_client:meta_owner:pick(Y),
    meta_bridge:meta_forward(true, Qualified), Qualified == meta_bridge:true,
    meta_slots(G, V, V, Row), Row == row(G,V,meta_client:V), var(V),
    V = later, Row == row(G,later,meta_client:later),
    meta_seen(M:local, Explicit), Explicit == M:local, var(M),
    Invalid = meta_owner:4,
    catch(Invalid, error(type_error(callable, Culprit), _), true), Culprit == Invalid,
    predicate_property(meta_slots(_,_,_,_), metapredicate(meta_slots(:,*,:,*))).

check_trace :-
    findall(Event, meta_trace(pick(_), Event),
            [enter(meta_client,pick(_)),exit(meta_client,pick(first)),exit(meta_client,pick(second))]),
    findall(X, meta_invoke(pick(X), meta_client:pick(X)), [first,second]),
    G = meta_owner:pick(Y),
    findall(Y, meta_invoke(G, meta_owner:pick(Y)), [owner]).

check_properties :-
    template(clause(_,_), clause(:,*)),
    template(asserta(_), asserta(:)),
    template(assertz(_), assertz(:)),
    template(retract(_), retract(:)),
    template(abolish(_), abolish(:)),
    template(predicate_property(_,_), predicate_property(:,*)),
    template(once(_), once(:)),
    template(\+ _, \+(:)),
    template(findall(_,_,_), findall(*,:,*)),
    template(bagof(_,_,_), bagof(*,:,*)),
    template(setof(_,_,_), setof(*,:,*)),
    \+ predicate_property(pick(_), metapredicate(_)),
    \+ predicate_property(write(_), metapredicate(_)).

template(Goal, Expected) :-
    findall(T, predicate_property(Goal, metapredicate(T)), [Expected]).
:- end_body(meta_client).
