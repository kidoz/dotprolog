% seed 2 StrictIso-vm
% SWI-Prolog dp_cut -2
dp_value(-2).
dp_value(4).
dp_value(-2).
dp_value(3).
dp_value(3).
dp_value(-4).
dp_value(-2).
dp_cut(X) :- dp_value(X), !.
dp_cut(-2).
