% The same calls must resolve through direct, module-qualified and runtime-built goals.
:- module(modern_meta_replacements, [verify/0]).
phrase(payload, two).
phrase(payload, three, tail).
asserta(payload).
assertz(payload).
retract(payload).
clause(payload, data).
predicate_property(payload, data).
payload :- fail.

verify :-
    phrase(payload, two),
    modern_meta_replacements:phrase(payload, three, tail),
    G = phrase(payload, two), call(G),
    H = phrase(payload, three, tail), call(H),
    modern_meta_replacements:asserta(payload),
    modern_meta_replacements:assertz(payload),
    modern_meta_replacements:retract(payload),
    modern_meta_replacements:clause(payload, data),
    modern_meta_replacements:predicate_property(payload, data).
