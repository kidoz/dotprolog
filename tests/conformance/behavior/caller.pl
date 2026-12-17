:- body(behavior_client).
:- import(behavior_source).

% Part 1, 7.8.3–4. Only the direct cut discards the caller's alternatives.
direct_cut(X) :- pick(X), !.
direct_cut(other).
opaque_cut(X) :- pick(X), call(!).
opaque_cut(other).

% Part 1, 7.8.9–10. Recovery runs on redo and can itself offer alternatives.
redo_throw(X) :- catch(late(X), retry, (X = recovered ; X = last)).

% Part 1, 7.7. A non-callable goal raises an error only when reached.
deferred_error(X) :-
    catch((invalid, X = unexpected), error(Formal, _),
          (Formal == type_error(callable, 42), X = caught)).
unreachable(unexpected) :- guarded.

% Bindings made by a failed probe must not constrain the following goal.
negation(X) :- \+ (pick(X), fail), var(X), pick(X).
failed_unification(X) :- pick(Y), pair(X, Y) \= pair(bound, c), var(X), X = Y.

% Commit only the condition. Keep the then branch and the next clause live.
conditional(X) :- (pick(Y) -> (X = Y ; X = then_again) ; X = wrong).
conditional(fallback).

% Part 1, 7.5.4. The running call keeps old. The next call sees new.
snapshot(X) :- current_item(X), (X == first -> change ; true).
fresh(X) :- current_item(X).

% Part 2, 6.6. The imported predicate resolves local/1 in its defining module.
local(client).
module_lookup(X) :- imported(X).
module_lookup(X) :- local(X).

% Part 3. Check repeated parses, the remaining input and ordinary failure.
grammar(X) :- phrase(token(X), [t, rest], Tail), Tail == [rest].
mismatch(X) :- phrase(token(X), [wrong]).
:- end_body(behavior_client).
