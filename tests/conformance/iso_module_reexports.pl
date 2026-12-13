:- module(reexport_client).
:- export(verify/0).
:- end_module(reexport_client).

:- module(facade).
:- reexport([relay, extras]).
:- reexport(other_relay, invoke/1).
:- end_module(facade).

:- module(relay).
:- reexport(provider, [invoke/1]).
:- end_module(relay).

:- module(other_relay).
:- reexport(provider).
:- end_module(other_relay).

:- module(extras).
:- export(tag/0).
:- end_module(extras).

:- module(provider).
:- metapredicate(invoke(:)).
:- end_module(provider).

:- body(reexport_client).
:- import(facade).
:- import(other_relay, invoke/1).
:- import([provider, facade]).
local.
verify :-
    tag,
    invoke(local),
    G = invoke(local), call(G),
    findall(ok, invoke(local), [ok]),
    findall(Source, predicate_property(invoke(_), imported_from(Source)), [facade,other_relay,provider]),
    findall(Path, predicate_property(facade:invoke(_), imported_from(Path)), [relay,other_relay]),
    findall(M, predicate_property(invoke(_), defined_in(M)), [provider]),
    findall(ok, current_predicate(invoke/1), [ok]),
    predicate_property(provider:invoke(_), exported),
    predicate_property(facade:invoke(_), exported),
    \+ predicate_property(invoke(_), exported),
    \+ predicate_property(reexport_client:invoke(_), exported).
:- end_body(reexport_client).

:- body(provider).
invoke(G) :- call(G).
:- end_body(provider).

:- body(extras).
tag.
:- end_body(extras).
