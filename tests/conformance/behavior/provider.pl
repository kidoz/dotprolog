:- body(behavior_source).
:- dynamic(item/1).

pick(a).
pick(a).
pick(b).

late(first).
late(_) :- throw(retry).
late(unreachable).

invalid :- 42.
guarded :- fail, 42.

item(first).
item(old).
current_item(X) :- item(X).
change :- retract(item(old)), assertz(item(new)).

imported(X) :- local(X).
local(source).

token(red) --> [t].
token(blue) --> [t].
token(red) --> [t].
:- end_body(behavior_source).
