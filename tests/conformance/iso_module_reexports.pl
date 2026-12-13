:- module(reexport_client).
:- export(verify/0).
:- end_module(reexport_client).

:- module(facade).
:- reexport([relay, extras]).
:- end_module(facade).

:- module(relay).
:- reexport(provider, [invoke/1]).
:- end_module(relay).

:- module(extras).
:- export(tag/0).
:- end_module(extras).

:- module(provider).
:- metapredicate(invoke(:)).
:- end_module(provider).

:- body(reexport_client).
:- import(facade).
local.
verify :-
    tag,
    invoke(local),
    G = invoke(local), call(G),
    predicate_property(invoke(_), imported_from(facade)),
    predicate_property(invoke(_), defined_in(provider)).
:- end_body(reexport_client).

:- body(provider).
invoke(G) :- call(G).
:- end_body(provider).

:- body(extras).
tag.
:- end_body(extras).
