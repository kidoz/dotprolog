% Keep the interfaces available when either body is compiled first.
:- module(behavior_source).
:- export([pick/1, late/1, invalid/0, guarded/0, current_item/1, change/0, imported/1, token//1]).
:- end_module(behavior_source).
:- module(behavior_client).
:- export([direct_cut/1, opaque_cut/1, redo_throw/1, deferred_error/1, unreachable/1,
           negation/1, conditional/1, failed_unification/1,
           snapshot/1, fresh/1, module_lookup/1, grammar/1, mismatch/1]).
:- end_module(behavior_client).
