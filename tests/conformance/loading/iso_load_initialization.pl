% A deferred goal sees a later definition. The host checks the exact output.
:- initialization((later, write(first))).
:- include('lib/inline.pl').
:- ensure_loaded('lib/once.pl').
:- ensure_loaded('./lib/once.pl').
:- initialization(write(last)).
later.
verify :- later.
