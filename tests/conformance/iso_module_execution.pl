% Part 2 section 6.6. A prior Modern alias competes with an explicit ISO import.
:- module(exec_other).
:- export(exec_pick/1).
:- end_module(exec_other).
:- module(exec_source).
:- export([exec_pick/1, exec_item/1, exec_run/1]).
:- set_prolog_flag(unknown, fail).
:- end_module(exec_source).
:- module(exec_bridge).
:- reexport(exec_source).
:- end_module(exec_bridge).
:- module(exec_late).
:- end_module(exec_late).
:- module(exec_client).
:- export(verify/0).
:- end_module(exec_client).

% Compile the client before the provider declares its dynamic procedure.
:- body(exec_client).
:- import(exec_bridge, exec_item/1).
direct(X) :- exec_item(X).
early(X) :- exec_pick(X).
:- end_body(exec_client).

:- body(exec_late).
read_later(X) :- future_pick(X).
:- op(500, xfx, joins).
:- set_prolog_flag(double_quotes, atom).
:- set_prolog_flag(char_conversion, on).
:- char_conversion(z, w).
:- end_body(exec_late).

:- body(exec_late).
sample(z joins "ok").
reader :- sample(joins(w,ok)), current_op(500,xfx,joins),
    current_prolog_flag(double_quotes,atom), current_char_conversion('z',w).
:- end_body(exec_late).

:- body(exec_other).
exec_pick(wrong).
:- end_body(exec_other).

:- body(exec_source).
:- dynamic(exec_item/1).
:- dynamic(missing_step/1).
exec_pick(X) :- local_choice(X).
exec_run(X) :- missing_step(X).
exec_run(last).
exec_item(one).
exec_item(two).
local_choice(first).
local_choice(second).
:- end_body(exec_source).

:- body(exec_client).
:- import(exec_bridge).
:- dynamic(client_missing/1).
local_choice(client).
verify :-
    exec_late:reader,
    abolish(exec_source:missing_step/1), abolish(client_missing/1),
    findall(X, early(X), [first,second]),
    findall(X, exec_pick(X), [first,second]),
    findall(Y, (G = exec_pick(Y), call(G)), [first,second]),
    findall(Z, exec_run(Z), [last]),
    findall(T, exec_bridge:exec_run(T), [last]),
    catch((client_missing(_), fail), error(existence_error(procedure, exec_client:client_missing/1), _), true),
    exec_source:set_prolog_flag(unknown, error),
    catch((exec_run(_), fail), error(existence_error(procedure, exec_source:missing_step/1), _), true),
    exec_source:set_prolog_flag(unknown, fail),
    findall(V, (direct(V), (V == one -> abolish(exec_source:exec_item/1) ; true)), [one,two]),
    catch((direct(_), fail), error(existence_error(procedure, exec_client:exec_item/1), _), true),
    catch((call(exec_item(_)), fail), error(existence_error(procedure, exec_client:exec_item/1), _), true),
    assertz(exec_source:exec_item(new)),
    findall(W, direct(W), [new]).
:- end_body(exec_client).

:- body(user).
:- import(exec_bridge, exec_pick/1).
exec_user(X) :- exec_pick(X).
:- end_body(user).
