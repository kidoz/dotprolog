:- dynamic('$profile_slot'/1).
verify :- G =.. ['$profile_slot',ok], assertz(G), call(G), retract(G), \+ call(G).
